using System.Text.Json;

namespace VRCGroupTools.Services;

public sealed record SavedBulkInviteAccount(string UserId, string DisplayName, string AuthCookie, string? TwoFactorCookie);

/// <summary>Only reusable session cookies are saved, through the existing Windows DPAPI store.</summary>
public sealed class BulkInviteAccountStore(ICacheService cache)
{
    public const string Key = "bulk-invite-accounts";
    public async Task<List<SavedBulkInviteAccount>> LoadAsync()
    {
        var json = await cache.LoadSecureAsync(Key);
        return string.IsNullOrEmpty(json) ? new() : JsonSerializer.Deserialize<List<SavedBulkInviteAccount>>(json) ?? new();
    }
    public Task SaveAsync(IEnumerable<SavedBulkInviteAccount> accounts) => cache.SaveSecureAsync(Key, JsonSerializer.Serialize(accounts));
}
