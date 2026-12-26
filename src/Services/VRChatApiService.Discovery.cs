using System.IO;
using Newtonsoft.Json;
using VRCGroupTools.Models;

namespace VRCGroupTools.Services;

public sealed record WorldCategory(string Name, int Art, params string[] Tags)
{
    public static readonly WorldCategory Popular = new("Popular", 23);
    public static readonly WorldCategory ForYou = new("For you", 21);
    public static readonly WorldCategory Saved = new("Saved", 0);

    // Art indexes are cells of the four-column theme sheet embedded with VRCGT.
    public static readonly WorldCategory[] Browse =
    [
        new("Hangouts", 0, "hangout", "social", "friends"),
        new("Cozy", 1, "chill", "cozy", "relax"),
        new("Games", 2, "game", "games", "minigames"),
        new("Music", 3, "music", "concert", "festival"),
        new("Horror", 4, "horror", "scary"),
        new("Fantasy", 5, "fantasy", "magic"),
        new("Cyberpunk", 6, "cyberpunk", "neon"),
        new("Space", 7, "space", "scifi"),
        new("Japan", 8, "japan", "japanese"),
        new("Forest", 9, "forest", "nature"),
        new("Beach", 10, "beach", "island", "ocean"),
        new("Rain", 11, "rain", "rainy"),
        new("Racing", 12, "racing", "cars", "driving"),
        new("Karaoke", 13, "karaoke", "singing"),
        new("Puzzles", 14, "puzzle", "escape"),
        new("Nightlife", 15, "club", "dance", "nightclub"),
        new("Adventure", 16, "exploration", "adventure"),
        new("Retro", 17, "retro", "synthwave", "vaporwave"),
        new("Cafés", 18, "cafe", "coffee"),
        new("Parkour", 19, "parkour", "platformer"),
        new("Art", 20, "art", "gallery", "museum"),
        new("Dreamlike", 21, "dream", "dreamcore", "surreal"),
        new("Sleep", 22, "sleep", "sleeping"),
        new("Festivals", 23, "fireworks", "festival", "party")
    ];
}

public partial class VRChatApiService
{
    // Keep discovery separate from name search. VRChat matches ANY included tag,
    // so adding system_approved to this query would swamp the requested theme.
    private sealed class Listing : WorldInfo
    {
        public string? ReleaseStatus { get; set; }
        public string[]? Tags { get; set; }
        public string[]? SupportedPlatforms { get; set; }
        public Build[]? UnityPackages { get; set; }
    }

    private sealed record Build(string? Platform);

    public async Task<IReadOnlyList<WorldSuggestion>> DiscoverWorldsAsync(WorldCategory category, CancellationToken token)
    {
        await RateLimitAsync(token);
        token.ThrowIfCancellationRequested();
        var url = $"worlds?apiKey={ApiKey}&n=60&offset=0&sort=popularity&order=descending&releaseStatus=public";
        if (category.Tags.Length > 0)
            url += "&tag=" + Uri.EscapeDataString(string.Join(',', category.Tags.Select(tag => "author_tag_" + tag)));
        using var response = await _httpClient.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        var worlds = JsonConvert.DeserializeObject<List<Listing>>(await response.Content.ReadAsStringAsync(token))
            ?? throw new InvalidDataException("Missing world listings.");
        var results = new List<WorldSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var world in worlds)
        {
            if (world?.ReleaseStatus != "public" || string.IsNullOrWhiteSpace(world.Name) ||
                world.Id?.StartsWith("wrld_", StringComparison.Ordinal) != true ||
                !Guid.TryParseExact(world.Id[5..], "D", out _) || !seen.Add(world.Id)) continue;

            var tags = (world.Tags ?? []).Where(t => t?.StartsWith("author_tag_", StringComparison.Ordinal) == true)
                .Select(t => t[11..].ToLowerInvariant()).Where(t => t.Length is > 0 and <= 64).Distinct().ToArray();
            var quest = world.SupportedPlatforms?.Contains("android", StringComparer.OrdinalIgnoreCase) == true ||
                world.UnityPackages?.Any(p => string.Equals(p?.Platform, "android", StringComparison.OrdinalIgnoreCase)) == true;
            results.Add(new(world.Id, world.Name, world.AuthorName, world.Capacity,
                ImageAddress(world.ThumbnailImageUrl) ?? ImageAddress(world.ImageUrl), quest, tags));
        }
        return results;
    }

    internal static string? ImageAddress(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0) return null;
        return uri.Host is "api.vrchat.cloud" or "api.vrchat.com" or "vrchat.com" ||
            uri.Host.EndsWith(".vrchat.cloud", StringComparison.Ordinal) ||
            uri.Host.EndsWith(".vrchat.com", StringComparison.Ordinal) ? uri.AbsoluteUri : null;
    }
}
