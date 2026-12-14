using System.Net;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed record WorldCard(WorldSuggestion World, bool IsSaved, string? Match, int Art)
{
    public string Byline => Match == null ? World.Author : $"{World.Author}  ·  #{Match}";
    public string? Thumbnail => VRChatApiService.ImageAddress(World.Thumbnail);
    public string Capacity => World.Capacity > 0 ? $"{World.Capacity} places" : "Capacity unknown";
    public string SaveLabel => (IsSaved ? "Remove from saved worlds: " : "Save for this group: ") + World.Name;
    public string UseLabel => "Use " + World.Name + " in this draft";
}

public sealed partial class WorldDiscoveryViewModel(IVRChatApiService api, ISettingsService settings,
    Func<string?> currentGroup, Action<WorldInfo> choose) : ObservableObject
{
    private const int PageSize = 6;
    private readonly Dictionary<WorldCategory, (DateTimeOffset Until, IReadOnlyList<WorldSuggestion> Items)> _cache = [];
    private CancellationTokenSource? _pending;
    private GroupConfiguration? _group;
    private IReadOnlyList<WorldSuggestion> _pool = [];
    private int _page;

    public WorldCategory[] Categories => WorldCategory.Browse;
    public string[] CapacityOptions { get; } = ["Any size", "10+", "20+", "30+", "40+", "50+", "60+", "70+", "80+"];
    [ObservableProperty] private WorldCategory? _category;
    public bool Gallery => Category == null;
    public int SavedCount => Saved.Count;
    public string Title => Category?.Name ?? "Choose a theme";
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private int _capacityIndex;
    [ObservableProperty] private bool _questOnly;
    [ObservableProperty] private IReadOnlyList<WorldCard> _cards = [];
    [ObservableProperty] private string _pageLabel = "";
    [ObservableProperty] private bool _hasNext;
    [ObservableProperty] private bool _hasPrevious;
    [ObservableProperty] private string _notice = "";

    private List<WorldSuggestion> Saved => _group?.SavedWorlds ?? [];
    private bool Active => IsOpen && currentGroup() == _group?.GroupId && _group != null;
    public string Guidance => Category == WorldCategory.Saved ? "Worlds saved for this group on this PC."
        : Category == WorldCategory.ForYou ? "Ranked by tags shared with this group’s saved worlds."
        : "Choose a world for your draft or bookmark it for this group.";
    public bool CanRefresh => !Loading && Category != WorldCategory.Saved;
    public bool CanClear => QuestOnly || CapacityIndex > 0;

    public void Open()
    {
        var id = currentGroup();
        var group = string.IsNullOrWhiteSpace(id) ? null : settings.GetGroupConfig(id);
        if (!ReferenceEquals(group, _group)) Reset();
        _group = group;
        IsOpen = true;
        ShowThemes();
        OnPropertyChanged(nameof(SavedCount));
    }

    [RelayCommand]
    private void ShowThemes()
    {
        Cancel();
        Category = null;
        Cards = [];
        Notice = Message = "";
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task BrowseAsync(WorldCategory category)
    {
        if (!IsOpen) return;
        Category = category;
        await LoadAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SurpriseAsync()
    {
        var choices = Categories.Where(c => c != Category).ToArray();
        return BrowseAsync(choices[Random.Shared.Next(choices.Length)]);
    }

    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        Cancel();
        Cards = [];
    }

    public void Reset()
    {
        Close();
        _cache.Clear();
        _pool = [];
        _group = null;
        Category = null;
        CapacityIndex = 0;
        QuestOnly = false;
        Notice = Message = "";
    }

    private void Cancel()
    {
        var previous = _pending;
        _pending = null;
        previous?.Cancel();
        Loading = false;
    }

    partial void OnCategoryChanged(WorldCategory? value)
    {
        OnPropertyChanged(nameof(Guidance));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(Gallery));
        OnPropertyChanged(nameof(Title));
    }

    partial void OnLoadingChanged(bool value) => OnPropertyChanged(nameof(CanRefresh));
    partial void OnCapacityIndexChanged(int value) => Filter();
    partial void OnQuestOnlyChanged(bool value) => Filter();

    private void Filter()
    {
        OnPropertyChanged(nameof(CanClear));
        if (Active && !Loading && !Gallery) ShowPage(0);
    }

    [RelayCommand]
    private void ClearFilters() { QuestOnly = false; CapacityIndex = 0; }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RefreshAsync() => LoadAsync(refresh: true);

    private async Task LoadAsync(bool refresh = false)
    {
        Cancel();
        Notice = PageLabel = Message = "";
        _pool = [];
        Cards = [];
        HasNext = HasPrevious = false;
        if (!Active) { Message = "Select a managed group to discover worlds."; return; }
        var category = Category;
        if (category == null) return;
        if (category == WorldCategory.Saved) { ShowPage(0); return; }
        if (!refresh && _cache.TryGetValue(category, out var cached) && cached.Until > DateTimeOffset.UtcNow)
        {
            _pool = cached.Items;
            ShowPage(0);
            return;
        }

        var query = category;
        if (category == WorldCategory.ForYou)
        {
            // Only the most frequent public creator tags are used in this query.
            var tags = Saved.SelectMany(s => s.Tags ?? []).Where(t => t is { Length: > 0 and <= 32 } &&
                t.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')).GroupBy(t => t)
                .OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key).ToArray();
            if (tags.Length == 0) { ShowPage(0); return; }
            query = category with { Tags = tags };
        }

        using var request = new CancellationTokenSource();
        _pending = request;
        Loading = true;
        Message = "Finding worlds…";
        try
        {
            var results = await api.DiscoverWorldsAsync(query, request.Token);
            if (!Active || _pending != request) return;
            _pool = results;
            _cache[category] = (DateTimeOffset.UtcNow.AddMinutes(10), results);
            ShowPage(0);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!Active || _pending != request) return;
            Message = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }
                ? "VRChat is busy. Wait before refreshing, or browse Saved."
                : "Couldn’t load worlds. Try Refresh or browse Saved.";
        }
        finally
        {
            if (_pending == request) { _pending = null; Loading = false; }
        }
    }

    private void ShowPage(int page)
    {
        var personal = Category == WorldCategory.ForYou;
        var saved = Saved;
        var ids = saved.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var source = Category == WorldCategory.Saved ? saved : _pool;
        var filtered = source.Where(w => (!QuestOnly || w.Quest) && w.Capacity >= Math.Max(0, CapacityIndex) * 10);
        var weights = saved.SelectMany(w => w.Tags ?? []).CountBy(t => t).ToDictionary();
        int Score(WorldSuggestion w) => (w.Tags ?? []).Sum(tag => weights.GetValueOrDefault(tag));
        if (personal)
            filtered = filtered.Where(w => !ids.Contains(w.Id) && Score(w) > 0).OrderByDescending(Score);

        var list = filtered.ToArray();
        _page = Math.Clamp(page, 0, Math.Max(0, list.Length - 1) / PageSize);
        var start = _page * PageSize;
        Cards = list.Skip(start).Take(PageSize).Select(w => new WorldCard(w, ids.Contains(w.Id),
            personal ? (w.Tags ?? []).Where(weights.ContainsKey).MaxBy(t => weights[t]) : null,
            (w.Tags ?? []).Select(tag => WorldCategory.Browse.FirstOrDefault(c => c.Tags.Contains(tag)))
                .FirstOrDefault(c => c != null)?.Art ?? Category?.Art ?? 0)).ToArray();
        PageLabel = list.Length == 0 ? "" : $"{start + 1}–{start + Cards.Count} of {list.Length}";
        HasPrevious = _page > 0;
        HasNext = start + PageSize < list.Length;
        Message = list.Length > 0 ? ""
            : Category == WorldCategory.Saved && saved.Count == 0 ? "Bookmark a world to save it here."
            : personal && weights.Count == 0 ? "Bookmark worlds with creator tags to get recommendations here."
            : CanClear ? "No worlds match these filters. Try a smaller group size or clear the filters."
            : personal ? "No new matches. Save a different world to explore more tags."
            : "No worlds found. Try another category or refresh.";
    }

    [RelayCommand] private void NextPage() { if (Active && HasNext) ShowPage(_page + 1); }
    [RelayCommand] private void PreviousPage() { if (Active && HasPrevious) ShowPage(_page - 1); }

    [RelayCommand]
    private void ToggleSaved(WorldCard card)
    {
        if (!Active || !Cards.Contains(card)) return;
        var previous = Saved;
        var next = previous.Where(s => !s.Id.Equals(card.World.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!card.IsSaved) next.Insert(0, card.World);
        _group!.SavedWorlds = next;
        if (!settings.TrySave())
        {
            _group.SavedWorlds = previous;
            Notice = "Couldn’t save the change. Your bookmarks are unchanged.";
            return;
        }
        OnPropertyChanged(nameof(SavedCount));
        _cache.Remove(WorldCategory.ForYou);
        Notice = card.IsSaved ? "Removed from Saved." : "Bookmarked for this group.";
        ShowPage(_page);
    }

    [RelayCommand]
    private void UseSuggestion(WorldCard card)
    {
        if (!Active || !Cards.Contains(card)) return;
        var world = card.World;
        Close();
        choose(new WorldInfo { Id = world.Id, Name = world.Name, AuthorName = world.Author,
            Capacity = world.Capacity, ThumbnailImageUrl = card.Thumbnail });
    }
}
