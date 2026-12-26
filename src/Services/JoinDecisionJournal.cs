using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

internal sealed record JoinReceipt(string User,string Actor,string Action,string Marker,string State,DateTime At)
{
    public string When => At.ToLocalTime().ToString("dd MMM yyyy HH:mm:ss");
}

internal sealed class JoinDecisionJournal(Func<AppDbContext> open)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> Active = new();
    internal static bool InFlight(string marker) => Active.ContainsKey(marker);

    private static string Prefix(string group) => $"join.v1.{group}.";
    internal static string Key(string group, string user, string? created) => Prefix(group) +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(user + "|" + created)))[..40];

    internal async Task<List<JoinReceipt>> HistoryAsync(string group,string? user=null,int limit=200)
    {
        using var db = open();
        string prefix = $"join.history.{group}.";
        var rows = await db.AppSettings.AsNoTracking().Where(x=>x.Key.StartsWith(prefix) &&
            (user==null || x.Key.StartsWith(prefix+user+"."))).OrderByDescending(x=>x.LastUpdated)
            .ThenByDescending(x=>x.Id).Take(limit).ToListAsync();
        var list = new List<JoinReceipt>();
        foreach (var row in rows)
        {
            try
            {
                var entry = System.Text.Json.JsonSerializer.Deserialize<JoinReceipt>(row.Value);
                if (entry == null || !entry.Marker.StartsWith($"pj.{group}.")) continue;
                if (entry.State=="Sending" && !InFlight(entry.Marker)) entry=entry with {State="Interrupted · unconfirmed"};
                list.Add(entry);
            }
            catch (System.Text.Json.JsonException) { continue; }
        }
        return list;
    }

    internal async Task<Dictionary<string,string>> ReadAsync(string group, IEnumerable<GroupJoinRequest> requests)
    {
        using var db = open();
        var aliases = requests.Select(r => (Id:Key(group,r.UserId,r.Identity),
            Legacy:!string.IsNullOrWhiteSpace(r.CreatedAt) ? Key(group,r.UserId,r.CreatedAt) : null)).ToArray();
        var keys = aliases.SelectMany(r=>new[]{r.Id,r.Legacy}).OfType<string>().Distinct().ToArray();
        var results = new Dictionary<string,string>();
        foreach (var batch in keys.Chunk(300))
            foreach (var row in await db.AppSettings.AsNoTracking().Where(x => batch.Contains(x.Key)).ToListAsync())
                results[row.Key] = row.Value;
        foreach (var item in aliases)
            if (item.Legacy != null && item.Legacy != item.Id && results.ContainsKey(item.Legacy))
                results.TryAdd(item.Id, "review|ambiguous");
        return results;
    }

    internal async Task<JoinDecision> SendAsync(string group, string user, string? created, string action,
        Func<bool> valid, IVRChatApiService api, string? legacy = null)
    {
        var marker = "pj." + Key(group,user,created)[8..];
        if (!Active.TryAdd(marker,0)) return JoinDecision.Unknown;
        try { return await SubmitAsync(group,user,created,action,valid,api,legacy); }
        finally { Active.TryRemove(marker,out _); }
    }

    private async Task<JoinDecision> SubmitAsync(string group,string user,string? created,string action,
        Func<bool> valid,IVRChatApiService api,string? legacy)
    {
        using var db = open();
        var key = Key(group, user, created);
        var attempt = Guid.NewGuid();
        var claim = $"{action}|{attempt}";
        var receipt = new JoinReceipt(user,api.CurrentUserId ?? "",action,"pj."+key[8..],"Sending",DateTime.UtcNow);
        var record = new AppSettingEntity {Key=$"join.history.{group}.{user}.{attempt}",LastUpdated=receipt.At,
            Value=System.Text.Json.JsonSerializer.Serialize(receipt)};
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var row = await db.AppSettings.SingleOrDefaultAsync(x => x.Key == key);
            if (!valid()) return JoinDecision.Stopped;
            if (row == null && !string.IsNullOrWhiteSpace(legacy) && legacy != created &&
                await db.AppSettings.AnyAsync(x=>x.Key==Key(group,user,legacy))) return JoinDecision.Unknown;
            if (row != null && row.Value != action + "|refused") return JoinDecision.Unknown;
            if (row == null) db.AppSettings.Add(row = new AppSettingEntity { Key = key });
            var pending = "pj." + key[8..];
            var marker = await db.AppSettings.SingleOrDefaultAsync(x => x.Key == pending);
            if (marker == null) db.AppSettings.Add(marker = new AppSettingEntity { Key = pending });
            db.AppSettings.Add(record);
            marker.Value = user + "|" + claim;
            marker.LastUpdated = DateTime.UtcNow;
            row.Value = claim;
            row.LastUpdated = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        JoinDecision result;
        try { result = valid() ? await api.DecideJoinAsync(group,user,action,valid) : JoinDecision.Stopped; }
        catch { result = JoinDecision.Unknown; }
        await using var finish = await db.Database.BeginTransactionAsync();
        var owned = db.AppSettings.Where(x => x.Key == key && x.Value == claim);
        if (result == JoinDecision.Stopped) await owned.ExecuteDeleteAsync();
        else if (result is JoinDecision.Rejected or JoinDecision.Confirmed)
        {
            var outcome = action + (result == JoinDecision.Confirmed ? "|confirmed" : "|refused");
            await owned.ExecuteUpdateAsync(x => x.SetProperty(r => r.Value, outcome));
        }
        if (result != JoinDecision.Unknown)
            await db.AppSettings.Where(x => x.Key == "pj." + key.Substring(8) && x.Value == user + "|" + claim).ExecuteDeleteAsync();
        var state = result switch
        {
            JoinDecision.Confirmed => action=="accept" ? "Approved" : "Declined",
            JoinDecision.Rejected => "Refused by server",
            JoinDecision.Stopped => "Stopped before sending",
            _ => "Unconfirmed"
        };
        record.LastUpdated=DateTime.UtcNow;
        record.Value=System.Text.Json.JsonSerializer.Serialize(receipt with {State=state,At=record.LastUpdated});
        await db.SaveChangesAsync();
        await finish.CommitAsync();
        return result;
    }
}
