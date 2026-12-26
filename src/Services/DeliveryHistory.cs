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
                try
                {
                    if (JsonSerializer.Deserialize<DeliveryReceipt>(row.Value) is { } receipt &&
                        prefix + receipt.EventId == row.Key && Enum.IsDefined(receipt.State))
                        result[receipt.EventId] = receipt;
                }
                catch (JsonException) { /* A damaged receipt must not hide moderation evidence. */ }
            }
        }
        return result;
    }

    internal async Task<List<DeliveryReceipt>> ReadAsync(string group)
    {
        using var db = open();
        var prefix = Prefix(group);
        var rows = await db.AppSettings.Where(x => x.Key.StartsWith(prefix)).OrderByDescending(x => x.LastUpdated)
            .Take(500).Select(x => x.Value).ToListAsync();
        return rows.Select(x => JsonSerializer.Deserialize<DeliveryReceipt>(x)!).ToList();
    }
}
