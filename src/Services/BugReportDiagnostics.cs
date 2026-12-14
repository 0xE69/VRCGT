using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VRCGroupTools.Models;

namespace VRCGroupTools.Services;

public static class BugReportDiagnostics
{
    private const int MaxFiles = 128;
    private const int PerFile = 2 * 1024 * 1024;
    private static readonly Regex Events = new(
        @"^\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3})\] \[(?<level>INFO|WARN|ERROR|DEBUG)\] \[(?<source>[a-zA-Z-]{1,32})\] (?<body>.*)$",
        RegexOptions.NonBacktracking);
    private static readonly HashSet<string> Sources = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACTIVITY", "API", "APP", "AUDIT-API", "AUDIT-SVC", "GROUP", "AUTO-CLOSER", "AUTO-CLOSER-VM", "BACKUP", "BACKUP-VM", "BACKUP-UI",
        "BINDING", "DASHBOARD", "DISCORD-RPC", "GROUP-INSTANCES", "GROUP-REQUESTS", "GroupInfo",
        "MainVM", "Members", "MODERATION", "MODERATION-DIALOG", "MODERATION-HELPER", "SECURITY",
        "SECURITY-UI", "STAFF", "UPDATE", "LoggingService"
    };
    private static readonly Regex Failure = new(
        @"\b(?:SqliteException|DbUpdateException|JsonException|JsonReaderException|InvalidOperationException|ArgumentException|IOException|FileNotFoundException|UnauthorizedAccessException|NullReferenceException|TimeoutException|HttpRequestException|TaskCanceledException|OperationCanceledException|CryptographicException|XamlParseException|InvalidDataException|ObjectDisposedException|NotSupportedException|FormatException|OutOfMemoryException)\b",
        RegexOptions.NonBacktracking);
    private static readonly Regex Status = new(@"\b(?:HTTP(?: (?:GET|POST|PUT|DELETE) \S+)?|status(?: code)?)[ :]+([1-5]\d\d)\b",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Frame = new(@"^\s*at VRCGroupTools\.(?<method>[a-zA-Z0-9._+<>]{1,170})\(", RegexOptions.NonBacktracking);
    private static readonly Regex SensitiveText = new(
        @"(?i)https?://\S+|(?:authorization|api[_-]?key|token|auth|cookie|password|twoFactorAuth|secret)\s*[""']?\s*[:=]\s*[^\r\n]+|(?:authcookie_|twoFactorAuth_|usr_|grp_)[\w-]+|[\w.+-]+@[\w.-]+\.\w+|[a-z]:\\[^\r\n]+",
        RegexOptions.NonBacktracking);

    public static string CleanDescription(string description) =>
        SensitiveText.Replace(description.Trim(), "[removed]").Replace("\0", "");

    // Only numeric preferences and switches are eligible. No serialized settings object, URLs, lists or IDs.
    public static string Configuration(ISettingsService settings)
    {
        static SortedDictionary<string, object?> Options<T>(T source) where T : class =>
            new(typeof(T).GetProperties().Where(p => p.CanRead && p.CanWrite &&
                    (p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType == typeof(double)))
                .ToDictionary(p => p.Name, p => p.GetValue(source)), StringComparer.Ordinal);

        var app = settings.Settings;
        var options = Options(app);
        options["Theme"] = app.Theme is "Light" or "Dark" ? app.Theme : "Custom";
        options["UpdateAction"] = app.UpdateAction is "Off" or "Notify" or "Auto Download" ? app.UpdateAction : "Other";
        return JsonSerializer.Serialize(new
        {
            App = options,
            Groups = settings.ManagedGroups.Select(g => new
            {
                Selected = g.GroupId == settings.CurrentGroupId,
                SwitchesAndLimits = Options<GroupConfiguration>(g)
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    // Convert retained VRCGT records into reviewed diagnostic facts. Free-form messages often contain secrets.
    private static readonly string[] KnownMessages = ["Logging initialized", "Services configured", "Checking for updates",
        "Creating LoginWindow", "Showing LoginWindow", "Application exiting", "Updated and relaunched",
        "Update failed", "rate limit", "connection", "timeout", "unavailable", "denied", "cancelled",
        "invalid group ID", "invalid audit response", "requested a pause", "timed out", "started", "stopped", "failed", "completed", "skipped", "exception", "error"];

    private static string? Classify(string text)
    {
        var frame = Frame.Match(text);
        if (frame.Success)
        {
            var method = frame.Groups["method"].Value;
            var dot = method.LastIndexOf('.');
            var type = dot <= 0 ? null : typeof(App).Assembly.GetType("VRCGroupTools." + method[..dot]);
            if (type != null && type.GetMethods(System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static)
                    .Any(m => m.Name == method[(dot + 1)..]))
                return "at VRCGroupTools." + method;
            return "Application stack frame";
        }
        var status = Status.Match(text);
        if (status.Success) return "HTTP " + status.Groups[1].Value;
        var failure = Failure.Match(text);
        if (failure.Success) return failure.Value;
        foreach (var item in KnownMessages)
            if (text.Contains(item, StringComparison.OrdinalIgnoreCase)) return item;
        return null;
    }

    private static string? Diagnostic(string line)
    {
        var match = Events.Match(line);
        if (!match.Success) return Classify(line);
        string source = match.Groups["source"].Value;
        if (!Sources.Contains(source)) source = "VRCGT";
        return $"{match.Groups["time"].Value}  {match.Groups["level"].Value}  {source}  " +
            (Classify(match.Groups["body"].Value) ?? "Event");
    }

    private static bool Linked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static string Collect(string description, string? config, bool includeLogs, string folder, CancellationToken token = default)
    {
        var report = new StringBuilder();
        report.AppendLine($"VRCGT {App.Version}    |    {RuntimeInformation.FrameworkDescription}");
        report.AppendLine($"{RuntimeInformation.OSDescription}    |    {RuntimeInformation.ProcessArchitecture}");
        report.AppendLine($"Prepared {DateTime.UtcNow:u}");
        report.AppendLine().AppendLine("REPORT").AppendLine(CleanDescription(description));
        if (config != null) report.AppendLine().AppendLine("CONFIGURATION").AppendLine(config);
        if (!includeLogs) return report.ToString();

        report.AppendLine().AppendLine("VRCGT DIAGNOSTICS");
        var files = new List<(string Label, FileInfo File)>();
        var skipped = 0;
        foreach (var (directory, pattern, label) in new[]
        {
            ("Logs", "log_*.txt", "Application"), ("CrashReports", "crash_*.txt", "Crash"),
            ("Logs", "crash_*.log", "Exception"), ("update-logs", "*.log", "Updater")
        })
        {
            var path = Path.Combine(folder, directory);
            if (!Directory.Exists(path)) continue;
            try
            {
                if (Linked(folder) || Linked(path)) { skipped++; continue; }
                var matches = new DirectoryInfo(path).EnumerateFiles(pattern, SearchOption.TopDirectoryOnly)
                    .Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint)).OrderByDescending(f => f.LastWriteTimeUtc);
                foreach (var file in matches)
                {
                    if (files.Count >= MaxFiles) { skipped++; break; }
                    files.Add((label, file));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }

        int read = 0;
        long budget = 64L * 1024 * 1024;
        foreach (var (label, file) in files.OrderByDescending(pair => pair.File.LastWriteTimeUtc))
        {
            token.ThrowIfCancellationRequested();
            if (budget <= 0) { skipped++; continue; }
            try
            {
                if (Linked(file.FullName)) { skipped++; continue; }
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = stream.Length;
                var count = Math.Min(Math.Min(length, PerFile), budget);
                stream.Position = length - count;
                budget -= count;
                var lines = new Queue<string>();
                int total = 0;
                foreach (var line in GroupActivityReader.CompleteRecords(stream, count, token))
                {
                    if (Diagnostic(line) is not string safe) continue;
                    total++;
                    if (lines.Count == 140) lines.Dequeue();
                    lines.Enqueue(safe);
                }
                read++;
                report.AppendLine().AppendLine($"{label} {read}    |    {file.LastWriteTimeUtc:u}");
                if (count != length || total > lines.Count) report.AppendLine("[Earlier entries omitted for size]");
                foreach (var line in lines) report.AppendLine(line);
                if (lines.Count == 0) report.AppendLine("[No recognized diagnostic events]");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        report.AppendLine().AppendLine($"Processed {read} files. " + (skipped > 0 ? "Some files were skipped." : "No read errors."));
        return report.ToString();
    }
}
