using System.IO;
using System.Security.Cryptography;
using System.Text;
using VRCGroupTools.Services;

internal static class BugReportTests
{
    private static void Check(bool value, string error)
    {
        if (!value) throw new Exception(error);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or CryptographicException or IOException) { return; }
        throw new Exception("Accepted an invalid report or overwrote a file");
    }

    public static void Run(string root)
    {
        using var fixture = new PreviewServices();
        fixture.Settings.SecurityAlertWebhookUrl = "https://discord.com/api/webhooks/123/PRIVATE";
        fixture.Settings.Theme = "PRIVATE";
        fixture.Settings.LastExportPath = @"C:\Users\PRIVATE\data.db";
        fixture.Groups[0].GroupName = "PRIVATE";
        var config = BugReportDiagnostics.Configuration((ISettingsService)fixture.GetService(typeof(ISettingsService))!);
        var logs = Directory.CreateDirectory(Path.Combine(root, "Logs")).FullName;
        var crashes = Directory.CreateDirectory(Path.Combine(root, "CrashReports")).FullName;
        var updates = Directory.CreateDirectory(Path.Combine(root, "update-logs")).FullName;
        File.WriteAllText(Path.Combine(logs, "log_PRIVATE.txt"), """
            [2026-12-14 10:11:12.012] [INFO] [APP] Startup PRIVATE cookie=PRIVATE
            [2026-12-14 10:11:12.020] [WARN] [API] HTTP 503 https://example.org/PRIVATE
            [2026-12-14 10:11:12.030] [ERROR] [PRIVATE] InvalidOperationException: PRIVATE
            [2026-12-14 10:11:12.040] [DEBUG] [GROUP-INSTANCES] HTTP GET groups/PRIVATE/instances?apiKey=PRIVATE 403 Forbidden
            [2026-12-14 10:11:12.041] [DEBUG] [GROUP-REQUESTS] HTTP 401
            [2026-12-14 10:11:12.042] [WARN] [AUDIT-API] HTTP 429 PRIVATE
            [2026-12-14 10:11:12.043] [WARN] [AUDIT-SVC] Invalid group ID PRIVATE
            [2026-12-14 10:11:12.044] [WARN] [GROUP] HTTP 404 HttpRequestException PRIVATE
            Authorization: Basic PRIVATE
            {"password":"PRIVATE","username":"PRIVATE"}
            PRIVATE
            """ + "\n");
        File.WriteAllText(Path.Combine(crashes, "crash_01.txt"), "Exception Type: System.FormatException\n  at VRCGroupTools.App.OnStartup() in C:\\Users\\PRIVATE\\File.cs:line 3\n");
        File.WriteAllText(Path.Combine(logs, "crash_02.log"), "System.NullReferenceException: PRIVATE\n");
        File.WriteAllText(Path.Combine(updates, "20261214-101010.log"), "Update failed: PRIVATE\n");
        File.WriteAllText(Path.Combine(logs, "other.txt"), "System.OutOfMemoryException\n");
        var text = BugReportDiagnostics.Collect("Problem loading group 🚀\nhttps://example.org/PRIVATE\npassword=PRIVATE\nPRIVATE@example.org", config, true, root);
        foreach (var expected in new[] { "HTTP 503", "GROUP-INSTANCES  HTTP 403", "GROUP-REQUESTS  HTTP 401", "AUDIT-API  HTTP 429",
            "AUDIT-SVC  invalid group ID", "GROUP  HTTP 404", "InvalidOperationException", "FormatException", "NullReferenceException",
            "Update failed", "UIZoom", "Processed 4 files", "Problem loading group 🚀" })
            Check(text.Contains(expected), "Missing diagnostic " + expected);
        foreach (var secret in new[] { "PRIVATE", "https://", "OutOfMemoryException", fixture.Groups[0].GroupId, "SecurityAlertWebhookUrl" })
            Check(!text.Contains(secret), "Sensitive or unexpected data escaped filtering");
        var minimal = BugReportDiagnostics.Collect("Problem", null, false, root);
        Check(!minimal.Contains("CONFIGURATION") && !minimal.Contains("DIAGNOSTICS"), "Opt-out ignored");
        using var receiver = RSA.Create(3072);
        using var wrong = RSA.Create(3072);
        var file = BugReportFile.Encrypt(text, receiver);
        Check(BugReportFile.Decrypt(file, receiver) == text, "Report differs from preview");
        Check(!file.SequenceEqual(BugReportFile.Encrypt(text, receiver)), "Reused encryption");
        Reject(() => BugReportFile.Decrypt(file, wrong));
        Reject(() => BugReportFile.Decrypt(file[..15], receiver));
        foreach (var position in new[] { 0, 8, 41, 424, 437, file.Length - 1 })
        {
            var changed = file.ToArray();
            changed[position] ^= 1;
            Reject(() => BugReportFile.Decrypt(changed, receiver));
        }
        var path = Path.Combine(root, "test.vrcgt-report");
        BugReportFile.Save(path, text);
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("Problem loading group"), "Unencrypted file");
        Reject(() => BugReportFile.Save(path, "replacement"));
        Reject(() => BugReportFile.Encrypt(new string('X', BugReportFile.MaxBytes + 1), receiver));
    }

    // Opt-in local acceptance check. Public CI has no private key and does not call this.
    public static void OwnerRoundTrip(string directory)
    {
        Check(BugReportFile.CanOpen, "Owner key unavailable");
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".vrcgt-report");
        const string text = "Synthetic VRCGT report · こんにちは";
        BugReportFile.Save(path, text);
        Check(BugReportFile.Read(path) == text, "Owner could not open synthetic file");
        Console.WriteLine("PASS owner key round trip " + BugReportFile.Fingerprint);
    }
}
