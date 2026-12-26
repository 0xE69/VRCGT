using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace VRCGroupTools.Services;

public sealed class CompanionEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Note { get; set; } = "";
    public string Discord { get; set; } = "";
    public string Status { get; set; } = "";
    public string Location { get; set; } = "";
    public string Avatar { get; set; } = "";
    public string Since { get; set; } = "";
    public DateTimeOffset First { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? Seen { get; set; }
    public bool Friend { get; set; }
    public bool Star { get; set; }
    public int Together { get; set; }
    public List<string> Names { get; set; } = [];
    public int[]? Activity { get; set; }
    [JsonIgnore] public string Favourite => Star ? "★" : "—";
    [JsonIgnore] public string Kind => Id.Split('_')[0] switch {
        "usr" => Friend ? "Friend" : "User", "wrld" => "World", "avtr" => "Avatar", "grp" => "Group", _ => "Other" };
}
public record CompanionEvent(DateTimeOffset At, string Kind, string Name, string Detail)
{
    [JsonIgnore] public string Clock => At.LocalDateTime.ToString("HH:mm");
}
public record CompanionBoard(string Name, string Layout, string Filter, bool ShowTime, bool ShowDetail);
public record SocialPreset(string Status, string Message);
public record CompanionExport(string Id, string Name, string Note, string Discord, bool Star, bool Friend);

public sealed class CompanionLibrary
{
    public Dictionary<string,CompanionEntry> Entries { get; set; } = [];
    public List<CompanionEvent> Events { get; set; } = [];
    public List<CompanionBoard> Boards { get; set; } = [new("Overview","Three columns","",true,true)];
    public List<SocialPreset> Presets { get; set; } = [];
    public List<string> Apps { get; set; } = [];
    public string OverlayFilter { get; set; } = "";
    public bool Monitor { get; set; }
    public bool Presence { get; set; }
    public bool Restart { get; set; }
    public string LaunchApproval { get; set; } = "";
    public bool Launch { get; set; }
    public bool TagPhotos { get; set; }
    public string PhotoFolder { get; set; } = "";
    public static string? Id(string value)
    {
        var match = Regex.Match(value.Trim(), @"(?<![\w-])(?:usr|avtr|wrld|grp)_[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}(?![\w-])", RegexOptions.IgnoreCase);
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }
    public static string PathFor(string id) => (id.Split('_')[0] switch {
        "usr"=>"users", "wrld"=>"worlds","avtr"=>"avatars","grp"=>"groups",_=>throw new ArgumentException() }) + "/" + id;
    public static bool PublicAddress(string address) =>
        Regex.IsMatch(address,@"^wrld_[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}:[0-9]+(?:~region\([a-z]+\))?\z");
    public static string LaunchUri(string address)
    {
        if (!PublicAddress(address)) throw new ArgumentException("Only confirmed public addresses can be shared.");
        var parts = address.Split(':');
        return $"https://vrchat.com/home/launch?worldId={parts[0]}&instanceId={Uri.EscapeDataString(parts[1])}";
    }
    public void Log(string kind,string name,string detail)
    {
        Events.Insert(0,new(DateTimeOffset.UtcNow,kind,name,detail));
        if (Events.Count>1500) Events.RemoveRange(1500,Events.Count-1500);
    }
    public CompanionEntry Put(string id,string name)
    {
        if (Id(id)!=id) throw new ArgumentException("Invalid VRChat ID");
        if (!Entries.TryGetValue(id,out var item)) Entries[id]=item=new(){Id=id,Name=name};
        if (name.Length>0 && name != item.Name && name != id)
        {
            if (item.Friend) { item.Names.Add(item.Name); Log("Name",name,"Previously "+item.Name); }
            item.Name=name;
        }
        return item;
    }
    public void Observe(CompanionEntry sample,DateTimeOffset at,bool online)
    {
        bool known=Entries.ContainsKey(sample.Id);
        var item=Put(sample.Id,sample.Name);
        if(!known)item.First=at;
        if(!item.Friend) Log("Friend",item.Name,"First observed on friends list");
        else if(item.Status!=sample.Status || item.Location!=sample.Location || item.Avatar!=sample.Avatar)
            Log("Presence",item.Name,$"{sample.Status} · {sample.Location} · {sample.Avatar}");
        item.Friend=true;
        if(sample.Since.Length>0) item.Since=sample.Since;
        item.Status=sample.Status; item.Location=sample.Location; item.Avatar=sample.Avatar;
        if(online && (item.Seen==null || at-item.Seen>=TimeSpan.FromMinutes(1)))
        {
            var local=at.LocalDateTime;
            (item.Activity ??= new int[168])[((int)local.DayOfWeek+6)%7*24+local.Hour]++;
            item.Seen=at;
        }
    }
    public IEnumerable<CompanionEntry> Find(string query)
    {
        var q=(Id(query)??query.Trim()).ToLowerInvariant();
        int Rank(CompanionEntry item)
        {
            if(item.Id==q) return 0;
            var name=item.Name.ToLowerInvariant();
            if(name.StartsWith(q,StringComparison.Ordinal)) return 1;
            if(name.Contains(q)||item.Id.Contains(q)||item.Discord.Contains(q,StringComparison.OrdinalIgnoreCase)) return 2;
            var i=0;
            foreach(var c in name) if(q[i]==c && ++i==q.Length) return 3;
            return 4;
        }
        return Entries.Values.Select(e=>(e,score:Rank(e))).Where(x=>x.score<4).OrderBy(x=>x.score)
            .ThenByDescending(x=>x.e.Star).ThenBy(x=>x.e.Name).Select(x=>x.e);
    }
    public List<CompanionExport> Export()=>Entries.Values.Select(x=>new CompanionExport(x.Id,x.Name,x.Note,x.Discord,x.Star,x.Friend)).ToList();
    public static (List<CompanionExport> Valid, List<int> Rejected) ReviewImport(IEnumerable<CompanionExport> rows)
    {
        List<CompanionExport> valid = [];
        List<int> rejected = [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        foreach (var x in rows)
        {
            index++;
            if (x == null || x.Id == null || Id(x.Id) != x.Id || x.Name == null || x.Note == null || x.Discord == null ||
                x.Name.Length > 200 || x.Note.Length > 4000 || x.Discord.Length > 128 || !seen.Add(x.Id))
                rejected.Add(index);
            else valid.Add(x);
        }
        return (valid, rejected);
    }

    public void ClearObservations(string id)
    {
        if (!Entries.TryGetValue(id, out var entry)) return;
        entry.Activity = null;
        entry.Seen = null;
        entry.Together = 0;
        entry.Names.Clear();
        entry.Location = entry.Avatar = entry.Status = "";
    }

    public DateTimeOffset? LastRecovery { get; set; }
    public bool CanRecover(DateTimeOffset now) => LastRecovery == null || now - LastRecovery >= TimeSpan.FromMinutes(30);

    public int Import(IEnumerable<CompanionExport> rows)
    {
        var count=0;
        foreach(var x in ReviewImport(rows).Valid)
        {
            if(!Entries.TryGetValue(x.Id,out var item)) item=Put(x.Id,x.Name);
            if(item.Note=="") item.Note=x.Note;
            if(item.Discord=="") item.Discord=x.Discord;
            item.Star|=x.Star;
            count++;
        }
        return count;
    }
}
