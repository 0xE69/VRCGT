namespace VRCGroupTools.Services;

// Keep display names separate from the membership IDs used for filters and API calls.
internal sealed class MemberRoleDirectory
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _unavailable = new(StringComparer.Ordinal);
    public IEnumerable<string> Ids => _names.Keys;
    public bool IsKnown(string id) => _names.ContainsKey(id);

    public MemberRoleDirectory(IEnumerable<GroupRole> roles)
    {
        var ordered = roles.Where(r => !string.IsNullOrWhiteSpace(r?.RoleId) &&
                !string.IsNullOrWhiteSpace(r.Name) && r.Name != r.RoleId)
            .DistinctBy(r => r.RoleId).OrderBy(r => r.RoleId, StringComparer.Ordinal);
        foreach (var group in ordered.GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var i = 0;
            foreach (var role in group)
                _names[role.RoleId] = group.Count() == 1 ? group.Key : $"{group.Key} ({++i})";
        }
    }

    public string Name(string id)
    {
        if (_names.TryGetValue(id, out var name)) return name;
        if (!_unavailable.TryGetValue(id, out name))
            _unavailable[id] = name = $"Unavailable role {_unavailable.Count + 1}";
        return name;
    }

    public static IEnumerable<string> Assigned(IEnumerable<string>? ids) =>
        (ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal);

    public string Summary(IEnumerable<string>? ids) => string.Join(", ", Assigned(ids).Select(Name));

    // Preserve historical names. Older backups sometimes stored raw role IDs in this field.
    public string BackupSummary(string? names, string? ids)
    {
        if (string.IsNullOrWhiteSpace(names))
            return Summary(ids?.Split(',', StringSplitOptions.TrimEntries));
        return string.Join(", ", names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => value.StartsWith("grol_", StringComparison.Ordinal) ? Name(value) : value));
    }

    public static async Task<List<GroupRole>> ReadCacheAsync(ICacheService cache, string groupId)
    {
        try { return await cache.LoadAsync<List<GroupRole>>($"group_roles_{groupId}") ?? []; }
        catch (Exception ex) { LoggingService.Error("Members", ex, "Could not read cached role names"); return []; }
    }

    public static async Task<List<GroupRole>> FetchAsync(IVRChatApiService api, ICacheService cache, string groupId)
    {
        List<GroupRole> roles;
        try { roles = await api.GetGroupRolesAsync(groupId); }
        catch (Exception ex) { LoggingService.Error("Members", ex, "Could not fetch role names"); return []; }
        if (roles is not { Count: > 0 }) return [];
        try { await cache.SaveAsync($"group_roles_{groupId}", roles); }
        catch (Exception ex) { LoggingService.Error("Members", ex, "Could not save role names"); }
        return roles;
    }
}
