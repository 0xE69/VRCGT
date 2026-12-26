using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class GroupPostsViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly MainViewModel _mainViewModel;
    private readonly ICacheService _cacheService;

    [ObservableProperty] private ObservableCollection<GroupPostItem> _posts = new();
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _canLoadMore = true;
    [ObservableProperty] private string _status = "Click Refresh to load posts";
    [ObservableProperty] private bool _showCreatePanel;
    [ObservableProperty] private bool _isBusy;
    
    // Create/Edit fields
    [ObservableProperty] private string _postTitle = string.Empty;
    [ObservableProperty] private string _postText = string.Empty;
    [ObservableProperty] private string _postVisibility = "group";
    [ObservableProperty] private bool _sendNotification = true;
    [ObservableProperty] private bool _isEditMode;
    [ObservableProperty] private string? _editingPostId;
    
    private string _publicationDraftKey = Guid.NewGuid().ToString();
    private int _offset;
    private string? _beforeEdit;
    private const int PageSize = 20;

    public ObservableCollection<string> VisibilityOptions { get; } = new(new[] { "group", "public" });

    public GroupPostsViewModel()
    {
        _apiService = App.Services.GetRequiredService<IVRChatApiService>();
        _mainViewModel = App.Services.GetRequiredService<MainViewModel>();
        _cacheService = App.Services.GetRequiredService<ICacheService>();
    }

    private long _generation;
    private ReviewScope? _source;
    private ReviewScope Current => new(_mainViewModel.GroupId, _apiService.CurrentUserId, _apiService.InvitationSession, _generation);
    private bool Valid(ReviewScope scope) => scope.Matches(_mainViewModel, _apiService, _generation);
    internal Func<string, bool> Confirm { get; set; } = ReviewScope.Confirm;

    public void ResetGroup()
    {
        _generation++;
        _source = null;
        IsBusy = false;
        CancelEdit();
        _publicationDraftKey = Guid.NewGuid().ToString();
        Posts.Clear();
        IsLoading = false;
        CanLoadMore = false;
        Status = "Refresh to load posts";
        _offset = 0;
    }

    [RelayCommand] private Task LoadPostsAsync() => LoadAsync();
    [RelayCommand] private Task LoadMoreAsync() => LoadAsync(more: true);
    [RelayCommand] private Task LoadFromCacheAsync() => LoadAsync(cached: true);

    private async Task LoadAsync(bool cached = false, bool more = false)
    {
        var scope = Current;
        if (IsLoading || IsBusy || !Valid(scope) || (more && (!CanLoadMore || _source != scope))) return;
        IsLoading = true;
        Status = "Loading posts…";
        try
        {
            var key = $"group_posts_{scope.Group}";
            List<GroupPostItem> rows;
            bool hasMore;
            if (cached)
            {
                var saved = await _cacheService.LoadAsync<List<GroupPostItem>>(key);
                if (!Valid(scope)) return;
                if (saved == null) { Status = "No cached posts found."; return; }
                rows = saved;
                hasMore = rows.Count >= PageSize;
            }
            else
            {
                var page = await _apiService.GetGroupPostsAsync(scope.Group, PageSize, more ? _offset : 0);
                if (!Valid(scope)) return;
                rows = more ? Posts.ToList() : new();
                rows.AddRange(page.Select(p => new GroupPostItem(p)));
                hasMore = page.Count >= PageSize;
                await _cacheService.SaveAsync(key, rows);
                if (!Valid(scope)) return;
            }
            Posts = new(rows);
            _offset = rows.Count;
            CanLoadMore = hasMore;
            _source = scope;
            Status = cached ? $"Loaded {rows.Count} cached posts." : $"Synced {rows.Count} posts at {DateTime.Now:t}.";
        }
        catch { if (Valid(scope)) Status = "Unable to load posts. Previous results retained."; }
        finally { if (_generation == scope.Generation) IsLoading = false; }
    }

    [RelayCommand]
    private void ToggleCreatePanel()
    {
        if (ShowCreatePanel && IsEditMode)
        {
            CancelEdit();
        }
        else
        {
            ShowCreatePanel = !ShowCreatePanel;
            if (ShowCreatePanel)
            {
                IsEditMode = false;
                EditingPostId = null;
                PostTitle = string.Empty;
                PostText = string.Empty;
                PostVisibility = "group";
                SendNotification = true;
            }
        }
    }

    [RelayCommand]
    private async Task CreatePostAsync()
    {
        var scope = Current;
        if (IsBusy || IsLoading || !Valid(scope) || (IsEditMode && _source != scope)) return;
        var groupId = scope.Group;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            Status = "Set a Group ID first";
            return;
        }

        if (string.IsNullOrWhiteSpace(PostTitle) || string.IsNullOrWhiteSpace(PostText))
        {
            Status = "Title and content are required";
            return;
        }

        IsBusy = true;
        Status = IsEditMode ? "Updating post..." : "Creating post...";

        try
        {
            if (_apiService is not IApprovalPublicationTransport transport) { Status = "Approval publisher unavailable."; return; }

            PublicationDraft Current() => new(IsEditMode ? EditingPostId ?? "" : _publicationDraftKey,
                _apiService.CurrentUserId ?? "", _mainViewModel.GroupId, IsEditMode ? "news-update" : "news",
                PostTitle, PostText, PostVisibility, SendNotification, ExistingPostId: IsEditMode ? EditingPostId : null);
            var original = IsEditMode ? _beforeEdit : null;
            var report = await new ApprovalPublisher(transport).PublishAsync(Current,
                preview => Task.FromResult(VRCGroupTools.Views.PublicationApprovalWindow.Confirm(preview, original)));
            if (!Valid(scope)) return;
            Status = report.ToString();
            if (report.Publication.State != "Confirmed") return;
            _publicationDraftKey = Guid.NewGuid().ToString();

            ShowCreatePanel = false;
            IsEditMode = false;
            EditingPostId = null;
            PostTitle = string.Empty;
            PostText = string.Empty;

            IsBusy = false;
            await LoadPostsAsync();
            if (Valid(scope)) Status = $"{report} · {Status}";
        }
        catch (Exception ex)
        {
            if (Valid(scope)) Status = $"Error: {ex.Message}";
        }
        finally
        {
            if (_generation == scope.Generation) IsBusy = false;
        }
    }

    [RelayCommand]
    private void EditPost(GroupPostItem post)
    {
        if (IsBusy || IsLoading || _source != Current || !Valid(Current) || !Posts.Contains(post)) return;
        _beforeEdit = $"{post.Title}\nAudience · {post.Visibility}\n\n{post.Text}";
        PostTitle = post.Title;
        PostText = post.Text;
        PostVisibility = post.Visibility;
        EditingPostId = post.Id;
        IsEditMode = true;
        ShowCreatePanel = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        _beforeEdit = null;
        ShowCreatePanel = false;
        IsEditMode = false;
        EditingPostId = null;
        PostTitle = string.Empty;
        PostText = string.Empty;
    }

    [RelayCommand]
    private async Task DeletePostAsync(GroupPostItem? post)
    {
        var scope = Current;
        if (post == null || IsBusy || IsLoading || string.IsNullOrWhiteSpace(post.Id)) return;
        var id = post.Id;
        bool Ready() => Valid(scope) && _source == scope && Posts.Contains(post) && post.Id == id;
        if (!Ready()) return;
        IsBusy = true;
        try
        {
            if (!Confirm($"Delete “{post.Title}” ({id})?\n{_mainViewModel.SelectedGroup?.GroupName} ({scope.Group})") || !Ready()) return;
            var accepted = await _apiService.DeleteGroupPostGuardedAsync(scope.Group, id, Ready);
            if (!Ready()) return;
            if (!accepted) { Status = "Action failed. Refresh to verify."; return; }
            Posts.Remove(post);
            _offset = Posts.Count;
            if (EditingPostId == id) CancelEdit();
            Status = "Post deleted.";
            try { await _cacheService.SaveAsync($"group_posts_{scope.Group}", Posts.ToList()); }
            catch { if (Valid(scope)) Status = "Post deleted. Cache update failed."; }
        }
        catch { if (Valid(scope)) Status = "Action unconfirmed. Refresh to verify."; }
        finally { if (_generation == scope.Generation) IsBusy = false; }
    }
}

public class GroupPostItem
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Visibility { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public string VisibilityIcon => Visibility == "public" ? "🌍" : "👥";

    public GroupPostItem() { }

    public GroupPostItem(GroupPost post)
    {
        Id = post.Id;
        Title = post.Title ?? "(No title)";
        Text = post.Text ?? "";
        Visibility = post.Visibility ?? "group";
        CreatedAt = post.CreatedAt.ToString("MMM dd, yyyy HH:mm");
    }
}
