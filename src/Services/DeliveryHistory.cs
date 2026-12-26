using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

internal enum DeliveryState { Sending, Delivered, CoolingDown, RateLimited, Rejected, Unconfirmed, Interrupted, ServerError }
internal sealed record DeliveryReceipt(string EventId, DateTime Utc, DeliveryState State, DateTimeOffset? RetryUtc)
{
    internal static readonly Guid Run = Guid.NewGuid();
    public Guid? Owner { get; init; }
    public string When => DateTime.SpecifyKind(Utc, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm:ss");
    public string Retry => RetryUtc?.ToLocalTime().ToString("dd MMM HH:mm:ss") ?? "—";
    public string Outcome => State switch
    {
        DeliveryState.Sending or DeliveryState.CoolingDown when Owner != Run => "Interrupted · unconfirmed",
        DeliveryState.CoolingDown when RetryUtc == null || RetryUtc <= DateTimeOffset.UtcNow => "Cooldown elapsed · unconfirmed",
        DeliveryState.Sending => "Awaiting confirmation",
        DeliveryState.CoolingDown => "Retry scheduled",
        DeliveryState.RateLimited => "Retry limit reached",
        DeliveryState.ServerError => "Server error",
        _ => State.ToString()
    };
}

internal sealed class DeliveryHistory(Func<AppDbContext> open)
{
    private static string Prefix(string group) => $"delivery.{group}.";
    internal async Task RecordAsync(string group, string id, DeliveryState state, DateTimeOffset? retry = null)
    {
        if (string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(id) || id.Length > 100 ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) return;
        try
        {
            using var db = open();
            var prefix = Prefix(group);
            var key = prefix + id;
            var now = DateTime.UtcNow;
            var json = JsonSerializer.Serialize(new DeliveryReceipt(id, now, state, retry) { Owner = DeliveryReceipt.Run });
            await using var tx = await db.Database.BeginTransactionAsync();
            var row = await db.AppSettings.SingleOrDefaultAsync(x => x.Key == key);
            if (row == null)
            {
                row = new AppSettingEntity { Key = key };
                db.AppSettings.Add(row);
            }
            row.Value = json;
            row.LastUpdated = now;
            await db.SaveChangesAsync();
            if (state == DeliveryState.Sending)
                await db.AppSettings.Where(x => x.Key.StartsWith(prefix)).OrderByDescending(x => x.LastUpdated)
                    .ThenByDescending(x => x.Id).Skip(500).ExecuteDeleteAsync();
            await tx.CommitAsync();
        }
        catch { LoggingService.Warn("DISCORD", "Local delivery history unavailable."); }
    }

    private static DeliveryReceipt? Parse(string prefix,string key,string value)
    {
        try
        {
            var receipt=JsonSerializer.Deserialize<DeliveryReceipt>(value);
            return receipt != null && receipt.Utc!=default && !string.IsNullOrWhiteSpace(receipt.EventId) &&
                receipt.EventId.Length<=100 && receipt.EventId.All(c=>char.IsAsciiLetterOrDigit(c) || c=='-' || c=='_') &&
                prefix+receipt.EventId==key && Enum.IsDefined(receipt.State) ? receipt : null;
        }
        catch(JsonException){ return null; }
    }

    internal async Task<Dictionary<string,DeliveryReceipt>> ForEventsAsync(string group, IEnumerable<string> events)
    {
        using var db = open();
        var prefix = Prefix(group);
        var keys = events.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Select(id => prefix + id).ToArray();
        var result = new Dictionary<string,DeliveryReceipt>();
        foreach (var batch in keys.Chunk(250))
        {
            var rows = await db.AppSettings.AsNoTracking().Where(x => batch.Contains(x.Key))
                .Select(x => new { x.Key, x.Value }).ToListAsync();
            foreach (var row in rows)
            {
                if(Parse(prefix,row.Key,row.Value) is { } receipt) result[receipt.EventId]=receipt;
            }
        }
        return result;
    }

    internal async Task<List<DeliveryReceipt>> ReadAsync(string group) => (await PageAsync(group)).Rows;

    internal async Task<DeliveryPage> PageAsync(string group)
    {
        using var db=open();
        var prefix=Prefix(group);
        var rows=await db.AppSettings.AsNoTracking().Where(x=>x.Key.StartsWith(prefix))
            .OrderByDescending(x=>x.LastUpdated).ThenByDescending(x=>x.Id).Take(500)
            .Select(x=>new{x.Key,x.Value}).ToListAsync();
        var good=rows.Select(x=>Parse(prefix,x.Key,x.Value)).OfType<DeliveryReceipt>().ToList();
        return new(good,rows.Count-good.Count);
    }

    internal async Task<string> EventAsync(string group,string id)
    {
        using var db=open();
        var item=await db.AuditLogs.AsNoTracking().Where(x=>x.GroupId==group && x.AuditLogId==id)
            .Select(x=>new{x.EventType,x.CreatedAt,x.ActorId,x.TargetId}).FirstOrDefaultAsync();
        if(item==null) return "No matching audit record in this workspace.";
        string User(string? value)=> VrcId.Is(value,"usr") ? value! : "Unavailable";
        var kind=item.EventType.All(c=>char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') ? item.EventType : "Audit event";
        return $"{kind} · {item.CreatedAt:u}\nActor {User(item.ActorId)}\nTarget {User(item.TargetId)}";
    }
}

internal sealed record DeliveryPage(List<DeliveryReceipt> Rows,int Skipped)
{
    public string Summary
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            int sent = Rows.Count(r => r.State == DeliveryState.Delivered);
            int failed = Rows.Count(r => r.State is DeliveryState.ServerError or DeliveryState.Rejected or DeliveryState.RateLimited);
            int cooling = Rows.Count(r => r.State == DeliveryState.CoolingDown && r.Owner == DeliveryReceipt.Run && r.RetryUtc > now);
            int pending = Rows.Count(r => r.State == DeliveryState.Sending && r.Owner == DeliveryReceipt.Run);
            int unknown = Rows.Count - sent - failed - cooling - pending;
            return $"{Rows.Count} receipts · {sent} delivered · {failed} failed · {cooling} cooling down · {pending} pending · {unknown} unconfirmed · {Skipped} damaged skipped";
        }
    }
}
