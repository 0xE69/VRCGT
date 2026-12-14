using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VRCGroupTools.Services;

// Only selected staff, UTC intervals and a room key with hashed instance modifiers
// are persisted. Avatar references have no association with a user.
public sealed record StaffVisit(string UserId, string Room, DateTime StartUtc, DateTime EndUtc, string Boundary);
public sealed record AvatarReference(string Id, DateTime SeenUtc);
public sealed record GroupLogScan(List<StaffVisit> Visits, List<AvatarReference> References, int Files, int Skipped);

public sealed class GroupActivityReader
{
    internal static readonly Regex Envelope = new("^" + VrchatLogFormat.OptionalHeader + @"(?<body>.*)$", RegexOptions.Compiled);
    private static readonly Regex Player = new(@"^OnPlayer(?<action>Joined|Left)\s+.+\s+\((?<id>" +
        VrchatLogFormat.UserId + @")\)\s*$", RegexOptions.Compiled);
    private static readonly Regex Avatar = new(@"^(?:Saving|Loading) Avatar Data:\s*(?<id>avtr_[a-fA-F0-9-]{36})\s*$", RegexOptions.Compiled);

    // One reader per group selection. Unchanged rotated logs need no fresh I/O.
    private sealed record FileResult(long Size, DateTime Modified, List<StaffVisit> Visits, List<AvatarReference> References);
    private readonly Dictionary<string, FileResult> _files = new(StringComparer.OrdinalIgnoreCase);
    private string? _group;
    private HashSet<string> _staff = [];

    internal static string? RoomKey(string? location, string groupId)
    {
        if (string.IsNullOrEmpty(location) || location.Length > 2048 || !ApprovalPublisher.Id(groupId, "grp")) return null;
        var parts = location.Split(':', 2);
        if (parts.Length != 2) return null;
        var groups = parts[1].Split('~').Where(x => x.StartsWith("group(", StringComparison.Ordinal)).ToList();
        return groups.Count == 1 && groups[0] == $"group({groupId})"
            ? LocalEncounterHistoryReader.InstanceKey(parts[0], parts[1]) : null;
    }

    public GroupLogScan Scan(string directory, string group, HashSet<string> staff, DateTime sinceUtc,
        DateTime nowUtc, bool scanAvatars, CancellationToken token = default)
    {
        if (_group != group || !_staff.SetEquals(staff))
        {
            _group = group;
            _staff = new(staff);
            _files.Clear();
        }
        var visits = new List<StaffVisit>();
        var avatars = new List<AvatarReference>();
        var names = Directory.Exists(directory) ? Directory.GetFiles(directory, "output_log*.txt") : [];
        int read = 0, skipped = 0;
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in names)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(path);
                if (file.LastWriteTimeUtc < sinceUtc || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (!_files.TryGetValue(path, out var data) || data.Size != file.Length ||
                    data.Modified != file.LastWriteTimeUtc || scanAvatars)
                {
                    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    data = Parse(input, file.LastWriteTimeUtc, group, staff, scanAvatars, token);
                    if (!scanAvatars) _files[path] = data;
                }
                visits.AddRange(data.Visits.Where(v => v.EndUtc >= sinceUtc && v.EndUtc <= nowUtc && v.StartUtc < v.EndUtc));
                if (scanAvatars) avatars.AddRange(data.References.Where(a => a.SeenUtc >= sinceUtc && a.SeenUtc <= nowUtc));
                retained.Add(path);
                read++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        foreach (var old in _files.Keys.Except(retained).ToArray()) _files.Remove(old);
        return new(visits, avatars, read, skipped);
    }

    private static FileResult Parse(FileStream input, DateTime modified, string group, HashSet<string> staff,
        bool scanAvatars, CancellationToken token)
    {
        var result = new FileResult(input.Length, modified, [], []);
        string? room = null, pending = null;
        var present = new Dictionary<string, DateTime>();
        var last = DateTime.MinValue;
        void Leave(string id, DateTime end, string boundary)
        {
            if (present.Remove(id, out var join) && end > join && room != null)
                result.Visits.Add(new(id, room, join, end, boundary));
        }
        void EndRoom(DateTime end, string boundary)
        {
            foreach (var user in present.Keys.ToArray()) Leave(user, end, boundary);
            room = pending = null;
        }

        foreach (var text in CompleteRecords(input, result.Size, token))
        {
            if (text.Length < 20 || text[0] != '2') continue;
            var header = Envelope.Match(text);
            if (!header.Groups["timestamp"].Success) continue;
            var stamp = VrchatLogFormat.Timestamp(header);
            if (stamp == default || TimeZoneInfo.Local.IsAmbiguousTime(stamp) || TimeZoneInfo.Local.IsInvalidTime(stamp))
            {
                EndRoom(last, "Clock gap");
                continue;
            }
            var when = stamp.ToUniversalTime();
            if (last - when > TimeSpan.FromSeconds(2)) EndRoom(last, "Clock gap");
            last = when;
            var body = header.Groups["body"].Value;
            if (scanAvatars && room != null && body.Contains("avtr_", StringComparison.Ordinal))
            {
                var id = Avatar.Match(body).Groups["id"].Value;
                if (ApprovalPublisher.Id(id, "avtr")) result.References.Add(new(id.ToLowerInvariant(), when));
            }
            const string prefix = "[Behaviour] ";
            if (!body.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var message = body[prefix.Length..];
            if (message.StartsWith("Joining or Creating Room:", StringComparison.Ordinal))
            {
                if (room != null) EndRoom(when, "Room change");
                continue;
            }
            if (message.StartsWith("Joining ", StringComparison.Ordinal) || message.StartsWith("Rejoining local world:", StringComparison.Ordinal))
            {
                EndRoom(when, "Room change");
                var address = message[(message.StartsWith("Joining ") ? 8 : "Rejoining local world:".Length)..].TrimStart();
                pending = RoomKey(address.Split(' ', 2)[0], group);
                continue;
            }
            if (message.StartsWith("Entering Room:") || Marker(message, "OnLeftRoom") || Marker(message, "OnDisconnected"))
            {
                EndRoom(when, "Observer left");
                continue;
            }
            if (Marker(message, "Successfully joined room") || Marker(message, "OnJoinedRoom"))
            {
                if (pending != null) { room = pending; pending = null; }
                continue;
            }
            if (room == null || !message.StartsWith("OnPlayer", StringComparison.Ordinal)) continue;
            var player = Player.Match(message);
            if (!player.Success) continue;
            var userId = player.Groups["id"].Value.ToLowerInvariant();
            if (!staff.Contains(userId)) continue;
            if (player.Groups["action"].Value == "Joined") present.TryAdd(userId, when);
            else Leave(userId, when, "Player left");
        }
        // An unfinished session is bounded by evidence in this file, never by the wall clock.
        EndRoom(last, "Last log entry");
        return result;
    }

    internal static bool Marker(string message, string value) => message == value ||
        message.StartsWith(value + " ", StringComparison.Ordinal) || message.StartsWith(value + ":", StringComparison.Ordinal);

    // Bound individual records, ignore a partially written last line and stop at the snapshot size.
    internal static IEnumerable<string> CompleteRecords(Stream input, long remaining, CancellationToken token)
    {
        var chunk = new byte[65536];
        var line = new byte[16384];
        var length = 0;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = input.Read(chunk, 0, (int)Math.Min(remaining, chunk.Length));
            if (read == 0) throw new EndOfStreamException();
            remaining -= read;
            for (int i = 0; i < read; i++)
            {
                if (chunk[i] == '\n')
                {
                    if (length > 0 && length <= line.Length)
                        yield return Encoding.UTF8.GetString(line, 0, length).TrimEnd('\r').TrimStart('\uFEFF');
                    length = 0;
                }
                else if (length < line.Length) line[length++] = chunk[i];
                else length = line.Length + 1;
            }
        }
    }
}
