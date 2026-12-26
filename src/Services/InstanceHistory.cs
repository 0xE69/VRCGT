using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VRCGroupTools.Services;

public sealed record InstanceJoin(DateTime AtUtc, string Name, string UserId)
{
    public string LocalTime => AtUtc.ToLocalTime().ToString("dd MMM yyyy  HH:mm:ss");
    public string Identity => UserId.Length == 0 ? "Name only" : UserId;
}

// Store neither launch URLs nor raw location modifiers. A short room number alone is not an identity.
public sealed record RoomAddress(string Key, string Region, string Access, bool AgeGated, bool Queue = false)
{
    public string WorldId => Key.Split(':')[0];
    public string Number => "#" + Key.Split(':')[1];

    public static RoomAddress? Parse(string? address, string group)
    {
        var key = GroupActivityReader.RoomKey(address, group);
        if (key == null) return null;
        var parts = address!.Split('~');
        string Value(string field)
        {
            var part = parts.FirstOrDefault(p => p.StartsWith(field + "(", StringComparison.Ordinal) && p.EndsWith(')'));
            return part?[(field.Length + 1)..^1].ToLowerInvariant() ?? "";
        }
        return new(key, Value("region"), Value("groupAccessType"), parts.Contains("ageGate"), parts.Contains("queue"));
    }
}

public sealed record LocalRoom(RoomAddress Address, DateTime SeenUtc, string WorldName, List<InstanceJoin> Joins);
public sealed record RoomScan(List<LocalRoom> Rooms, int Files, int Skipped);
public sealed record RoomSnapshot(RoomAddress Address, DateTime SeenUtc, string Name, DateTime? CreatedUtc, bool Queue);
public sealed record RoomEvent(RoomAddress Address, DateTime At, bool Opening, string? ActorId, string? ActorName, string? Title, string? Terminal=null);
public sealed class InstanceArchive
{
    public string? GroupId { get; set; }
    public List<RoomEvent> Events { get; set; } = [];
    public List<LocalRoom> Rooms { get; set; } = [];
    public Dictionary<string, RoomSnapshot> Seen { get; set; } = [];
    public Dictionary<string, WorldInfo> Worlds { get; set; } = [];

    // A growing file is read again. Union its complete events with earlier snapshots and rotated files.
    public void Merge(RoomScan scan)
    {
        Rooms = Rooms.Concat(scan.Rooms).GroupBy(x => (x.Address.Key, x.SeenUtc))
            .Select(g => g.First() with { Joins = g.SelectMany(x => x.Joins).Distinct().OrderBy(x => x.AtUtc).ToList() })
            .ToList();
    }
}

public sealed class InstanceLogReader
{
    private readonly Dictionary<string, (long Size, DateTime Modified, List<LocalRoom> Rooms)> _files = new();

    public RoomScan Scan(string folder, string group, CancellationToken token = default)
    {
        List<LocalRoom> rooms = [];
        int files = 0, skipped = 0;
        foreach (var path in Directory.Exists(folder) ? Directory.GetFiles(folder, "output_log*.txt") : [])
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(path);
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var key = group + "|" + path;
                if (!_files.TryGetValue(key, out var data) || data.Size != file.Length || data.Modified != file.LastWriteTimeUtc)
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    data = (file.Length, file.LastWriteTimeUtc, Parse(stream, file.Length, group, token));
                    _files[key] = data;
                }
                rooms.AddRange(data.Rooms);
                files++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        return new(rooms, files, skipped);
    }

    private static List<LocalRoom> Parse(Stream stream, long length, string group, CancellationToken token)
    {
        List<LocalRoom> rooms = [];
        RoomAddress? pending = null;
        LocalRoom? room = null;
        var title = "";
        DateTime last = default;
        foreach (var line in GroupActivityReader.CompleteRecords(stream, length, token))
        {
            if (line.Length < 20 || line[0] != '2' || !(line.Contains("[Behaviour]") || line.Contains("[Player]"))) continue;
            var header = GroupActivityReader.Envelope.Match(line);
            if (!header.Groups["timestamp"].Success) continue;
            var stamp = VrchatLogFormat.Timestamp(header);
            if (stamp == default || TimeZoneInfo.Local.IsAmbiguousTime(stamp) || TimeZoneInfo.Local.IsInvalidTime(stamp))
            {
                room = null; pending = null; title = ""; continue;
            }
            var at = stamp.ToUniversalTime();
            if (last - at > TimeSpan.FromSeconds(2)) { room = null; pending = null; title = ""; }
            last = at;
            var body = header.Groups["body"].Value;
            const string prefix = "[Behaviour] ";
            if (body.StartsWith(prefix, StringComparison.Ordinal))
            {
                var message = body[prefix.Length..];
                if (message.StartsWith("Entering Room:") || GroupActivityReader.Marker(message, "OnLeftRoom") ||
                    GroupActivityReader.Marker(message, "OnDisconnected"))
                {
                    room = null; pending = null;
                    title = message.StartsWith("Entering Room:") ? message["Entering Room:".Length..].Trim() : "";
                    continue;
                }
                if (message.StartsWith("Joining or Creating Room:")) { room = null; continue; }
                if (message.StartsWith("Joining ") || message.StartsWith("Rejoining local world:"))
                {
                    room = null;
                    var address = message[(message.StartsWith("Joining ") ? 8 : "Rejoining local world:".Length)..].TrimStart();
                    pending = RoomAddress.Parse(address.Split(' ', 2)[0], group);
                    if (pending == null) title = "";
                    continue;
                }
                if (GroupActivityReader.Marker(message, "Successfully joined room") || GroupActivityReader.Marker(message, "OnJoinedRoom"))
                {
                    if (pending != null)
                    {
                        room = new(pending, at, title, []);
                        rooms.Add(room);
                    }
                    pending = null; title = "";
                    continue;
                }
            }
            if (room == null) continue;
            var match = LocalEncounterHistoryReader.Joined.Match(line);
            if (match.Success) room.Joins.Add(new(at, match.Groups["name"].Value.Trim(), match.Groups["id"].Value.ToLowerInvariant()));
        }
        return rooms;
    }
}

public sealed partial class HistoryRoom(RoomAddress address) : ObservableObject
{
    public RoomAddress Address { get; } = address;
    internal List<(DateTime At,string? Kind)> Terminals {get;}=[];
    internal List<string> Timeline(IEnumerable<StaffVisit> visits,IEnumerable<CloserNote> notes,DateTime until)
    {
        List<(DateTime At,string Text)> facts=[];
        if(OpenedUtc is DateTime opened) facts.Add((opened,"Opened · "+Opener));
        foreach(var t in Terminals.Distinct()) facts.Add((t.At,t.Kind switch {
            "delete"=>"Audit · deleted","close"=>"Audit · closed",_=>"Audit · closed or deleted"}));
        foreach(var j in Joins) facts.Add((j.AtUtc,"Joined · "+j.Name));
        if(OpenedUtc is DateTime from)
        {
            var end=ClosedUtc is DateTime close && close<until ? close : until;
            foreach(var v in visits.Where(v=>v.Room==Address.Key && v.StartUtc>=from && v.StartUtc<end))
            {
                var stop=v.EndUtc<end?v.EndUtc:end;
                if(stop>=v.StartUtc) facts.Add((v.StartUtc,$"Staff observed · {v.UserId} · {(stop-v.StartUtc).TotalMinutes:0.#} min"));
            }
            foreach(var n in notes.Where(n=>n.Key==Address.Key && n.At>=from && n.At<until &&
                (n.At<=end || (n.Closed && n.At<=end.AddSeconds(30)))))
                facts.Add((n.At,"Auto Closer · "+n.Reason+" · "+(n.Opener??"Opener unknown")));
        }
        var lines=facts.OrderBy(f=>f.At).Select(f=>$"{f.At.ToLocalTime():dd MMM yyyy HH:mm:ss}    {f.Text}").ToList();
        if(OpenedUtc==null) lines.Insert(0,"Opening unknown · staff and closer observations cannot be attributed.");
        if(ClosedUtc==null) lines.Add(Live?"Open at last refresh":"Closing time unknown");
        return lines;
    }
    public DateTime? OpenedUtc { get; set; }
    public DateTime? ClosedUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public bool Live { get; set; }
    public bool Queue { get; set; } = address.Queue;
    public int? Players { get; set; }
    public string Opener { get; set; } = "Unknown";
    public string? OpenerId { get; set; }
    public List<InstanceJoin> Joins { get; set; } = [];
    public string Title { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WorldName)), NotifyPropertyChangedFor(nameof(Thumbnail)),
        NotifyPropertyChangedFor(nameof(WorldDetails))]
    private WorldInfo? _world;

    public string WorldName => !string.IsNullOrWhiteSpace(World?.Name) ? World.Name :
        !string.IsNullOrWhiteSpace(Title) ? Title : Address.WorldId;
    public string WorldDetails => (Players.HasValue ? $"{Players} here now   \u00b7   " : "") +
        (World == null ? Address.WorldId : $"{World.AuthorName}   ·   Capacity {World.Capacity}");
    public string? Thumbnail => Uri.TryCreate(World?.ThumbnailImageUrl ?? World?.ImageUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && (uri.Host == "vrchat.com" || uri.Host.EndsWith(".vrchat.com") ||
        uri.Host.EndsWith(".vrchat.cloud")) ? uri.AbsoluteUri : null;
    public string State => Live ? "Open" : ClosedUtc.HasValue ? "Closed" : "Unknown";
    public string Opened => OpenedUtc?.ToLocalTime().ToString("dd MMM yyyy  HH:mm") ?? "Unknown";
    public string Closed => ClosedUtc?.ToLocalTime().ToString("dd MMM yyyy  HH:mm") ?? (Live ? "In progress" : "Unknown");
    public string Summary => string.Join("   ·   ", new[] { Address.Number, Address.Region.ToUpperInvariant(),
        Address.Access, Address.AgeGated ? "18+" : "" }.Where(v => v.Length != 0));
    public string JoinSummary => $"{Joins.Count} recorded joins";
    public string OpenerDetails => string.IsNullOrEmpty(OpenerId) ? Opener : $"{Opener}\n{OpenerId}";
}

public static class InstanceHistory
{
    public static IEnumerable<AuditLogEntry> AuditPage(JsonElement? page, string group)
    {
        if (page is not { ValueKind: JsonValueKind.Object } json || !json.TryGetProperty("results", out var rows)
            || rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Missing audit results.");
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("groupId", out var id) ||
                id.ValueKind != JsonValueKind.String || id.GetString() != group) continue;
            var item = AuditLogService.ParseAuditLogEntry(row, group);
            if (item?.EventType is "group.instance.create" or "group.instance.close" or "group.instance.delete")
                yield return item;
        }
    }

    private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Unspecified
        ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();

    public static List<HistoryRoom> Build(string group, IEnumerable<AuditLogEntry> audit, InstanceArchive archive,
        IEnumerable<GroupInstanceDetails> active, DateTime now)
    {
        if (archive.GroupId != null && archive.GroupId != group)
            throw new InvalidDataException("This instance archive belongs to another group.");
        archive.GroupId = group;
        Dictionary<string, List<HistoryRoom>> timelines = [];
        List<HistoryRoom> Timeline(RoomAddress address)
        {
            if (!timelines.TryGetValue(address.Key, out var rows)) timelines.Add(address.Key, rows = []);
            return rows;
        }
        HistoryRoom At(RoomAddress address, DateTime at)
        {
            var rows = Timeline(address);
            var row = rows.LastOrDefault(x => (x.OpenedUtc == null || x.OpenedUtc <= at) &&
                (x.ClosedUtc == null || x.ClosedUtc >= at));
            if (row == null)
            {
                row = new(address);
                var index = rows.FindIndex(x => (x.OpenedUtc ?? x.ClosedUtc) > at);
                rows.Insert(index < 0 ? rows.Count : index, row);
            }
            if (row.LastSeenUtc < at) row.LastSeenUtc = at;
            return row;
        }

        // Keep room facts separate from the audit poller's notification and security processing.
        var facts = new HashSet<RoomEvent>(archive.Events);
        foreach (var e in audit.Where(e => e.EventType is "group.instance.create" or "group.instance.close" or "group.instance.delete")
            .Where(e => e.CreatedAt != default && Utc(e.CreatedAt) <= now))
        {
            var address = RoomAddress.Parse(e.TargetId, group);
            if (address == null) continue;
            var opening = e.EventType == "group.instance.create";
            facts.Add(new(address, Utc(e.CreatedAt), opening, opening ? e.ActorId : null, opening ? e.ActorName : null, e.WorldName, opening ? null : e.EventType.Split('.').Last()));
        }
        archive.Events = facts.OrderBy(e => e.At).ThenByDescending(e => e.Opening).ToList();
        foreach (var e in archive.Events)
        {
            var address = e.Address;
            var rows = Timeline(address);
            var row = rows.LastOrDefault();
            var at = e.At;
            if (e.Opening)
            {
                if (row?.OpenedUtc == at)
                {
                    if (row.OpenerId != e.ActorId) { row.Opener = "Unknown"; row.OpenerId = null; }
                    continue;
                }
                row = new(address) { OpenedUtc = at, OpenerId = e.ActorId,
                    Opener = !string.IsNullOrWhiteSpace(e.ActorName) && e.ActorName != "Unknown" ? e.ActorName : e.ActorId ?? "Unknown" };
                rows.Add(row);
            }
            else
            {
                // Consecutive terminal signals do not prove a second session.
                if (row?.ClosedUtc is DateTime closed && (closed == at ||
                    (!archive.Rooms.Any(v=>v.Address.Key==address.Key && v.SeenUtc>closed && v.SeenUtc<=at) &&
                     !(archive.Seen.TryGetValue(address.Key,out var visit) && visit.SeenUtc>closed && visit.SeenUtc<=at)))) { row.Terminals.Add((at,e.Terminal)); continue; }
                if (row == null || row.ClosedUtc.HasValue) rows.Add(row = new(address));
                row.Terminals.Add((at,e.Terminal));
                row.ClosedUtc = at;
            }
            row.LastSeenUtc = at;
            if (!string.IsNullOrWhiteSpace(e.Title)) row.Title = e.Title;
        }
        foreach (var visit in archive.Rooms.OrderBy(r => r.SeenUtc))
        {
            var row = At(visit.Address, visit.SeenUtc);
            if (row.Title.Length == 0) row.Title = visit.WorldName;
            foreach (var join in visit.Joins) At(visit.Address, join.AtUtc).Joins.Add(join);
        }

        Dictionary<string, int?> live = [];
        foreach (var instance in active)
        {
            var location = instance.FullLocation ?? $"{instance.WorldId}:{instance.InstanceId}";
            var address = RoomAddress.Parse(location, group);
            if (address == null && !location.Contains("group(") && VrcId.Is(instance.WorldId, "wrld"))
            {
                // Compact group responses sometimes omit modifiers. Never guess between possible matches.
                var number = instance.InstanceId.Split('~')[0];
                var matches = timelines.Values.SelectMany(r => r).Where(r => r.Address.WorldId == instance.WorldId &&
                    r.Address.Number == "#" + number && !r.ClosedUtc.HasValue).Select(r => r.Address).Distinct().ToList();
                if (matches.Count == 1 && !instance.InstanceId.Contains('~')) address = matches[0];
                else if (LocalEncounterHistoryReader.InstanceKey(instance.WorldId, instance.InstanceId) is string key)
                    address = new(key, instance.Region, instance.AccessType ?? "", instance.AgeGated);
            }
            if (address == null) continue;
            live[address.Key] = instance.HasUserCount ? instance.UserCount : null;
            archive.Seen[address.Key] = new(address, now, instance.WorldName,
                instance.CreatedAt == default ? null : Utc(instance.CreatedAt), instance.QueueEnabled);
        }
        foreach (var snapshot in archive.Seen.Values)
        {
            var row = At(snapshot.Address, snapshot.SeenUtc);
            row.Live = live.TryGetValue(snapshot.Address.Key, out var players) && !row.ClosedUtc.HasValue;
            if (row.Live) row.Players = players;
            row.Queue = snapshot.Queue || snapshot.Address.Queue;
            if (snapshot.CreatedUtc <= snapshot.SeenUtc) row.OpenedUtc ??= snapshot.CreatedUtc;
            if (!string.IsNullOrWhiteSpace(snapshot.Name)) row.Title = snapshot.Name;
        }
        var all = timelines.Values.SelectMany(r => r).ToList();
        foreach (var row in all)
        {
            row.World = archive.Worlds.GetValueOrDefault(row.Address.WorldId);
            row.Joins = row.Joins.Distinct().OrderByDescending(j => j.AtUtc).ToList();
        }
        return all.OrderByDescending(r => r.Live).ThenByDescending(r => r.OpenedUtc ?? r.LastSeenUtc).ToList();
    }
}

internal sealed record CloserNote(string Key, DateTime At, string Reason, string? Opener, bool Closed=false)
{
    internal static async Task RecordAsync(ICacheService cache,string group,string location,string? opener,string reason,bool closed=false)
    {
        try
        {
            var room=GroupActivityReader.RoomKey(location,group);
            if(room==null) return;
            var key="closer_notes_"+group;
            var notes=await cache.LoadAsync<List<CloserNote>>(key)??[];
            var now=DateTime.UtcNow;
            if(!closed && notes.LastOrDefault(n=>n.Key==room) is {} last && last.Opener==opener &&
                last.Reason==reason && last.At>now.AddMinutes(-5)) return;
            notes.Add(new(room,now,reason,opener,closed));
            await cache.SaveAsync(key,notes.TakeLast(2000).ToList());
        }
        catch(Exception){LoggingService.Warn("AUTO-CLOSER","Could not record local decision");}
    }
}
