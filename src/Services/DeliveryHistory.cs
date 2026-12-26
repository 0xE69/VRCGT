using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

internal enum DeliveryState { Sending, Delivered, CoolingDown, RateLimited, Rejected, Unconfirmed, Interrupted, ServerError }
internal sealed record DeliveryReceipt(string EventId, DateTime Utc, DeliveryState State, DateTimeOffset? RetryUtc)
{
    public string When => DateTime.SpecifyKind(Utc, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm:ss");
    public string Retry => RetryUtc?.ToLocalTime().ToString("dd MMM HH:mm:ss") ?? "—";
    public string Outcome => State switch
    {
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
            var json = JsonSerializer.Serialize(new DeliveryReceipt(id, now, state, retry));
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

    internal async Task<List<DeliveryReceipt>> ReadAsync(string group)
    {
        using var db = open();
        var prefix = Prefix(group);
        var rows = await db.AppSettings.Where(x => x.Key.StartsWith(prefix)).OrderByDescending(x => x.LastUpdated)
            .Take(500).Select(x => x.Value).ToListAsync();
        return rows.Select(x => JsonSerializer.Deserialize<DeliveryReceipt>(x)!).ToList();
    }
}
