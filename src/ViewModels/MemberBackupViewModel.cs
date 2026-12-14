using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class MemberBackupViewModel : ObservableObject
{
    private readonly IMemberBackupService _backupService;
    private readonly ISettingsService _settingsService;
    private readonly ICacheService _cache;
    private int _revision;
    private string? _loadedGroup;
    private string? CurrentGroup => _settingsService.CurrentGroupId ?? _settingsService.Settings.GroupId;

    [ObservableProperty] private string _memberSearch = "";
    [ObservableProperty] private bool _showMissingOnly;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUseSnapshot))] private bool _isComparing;
    [ObservableProperty] private List<MemberBackupItemViewModel> _visibleMembers = [];
    public bool IsBrowsing => SelectedBackup != null;
    public bool CanUseSnapshot => SelectedBackup != null && BackupMembers.Count == SelectedBackup.MemberCount && BackupMembers.Count != 0 && !IsComparing && !IsLoadingMembers && !IsRestoringBackup;
    public string ResultCount => $"{VisibleMembers.Count:N0} of {BackupMembers.Count:N0} members";
    public string EmptyMessage => BackupMembers.Count == 0 ? "No saved members to display." : "No members match these filters.";

    partial void OnMemberSearchChanged(string value) => FilterRows();
    partial void OnShowMissingOnlyChanged(bool value) => FilterRows();

    private void FilterRows()
    {
        var query = MemberSearch.Trim();
        VisibleMembers = BackupMembers.Where(row => (!ShowMissingOnly || row.IsMissing) &&
            (query.Length == 0 || row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.UserId.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.RoleNames?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        OnPropertyChanged(nameof(ResultCount));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(CanUseSnapshot));
    }

    [RelayCommand]
    private void BackToList()
    {
        if (IsRestoringBackup) return;
        ClearSnapshot();
        StatusMessage = "";
    }

    private void ClearSnapshot()
    {
        _revision++;
        SelectedBackup = null;
        ComparisonResult = null;
        IsLoadingMembers = false;
        IsComparing = false;
        BackupMembers = [];
        MemberSearch = "";
        ShowMissingOnly = false;
        FilterRows();
    }

    public void ResetGroup()
    {
        ClearSnapshot();
        Backups.Clear();
        _loadedGroup = null;
        BackupDescription = "";
        ShowProgress = false;
        StatusMessage = "";
        IsLoadingBackups = false;
    }

    [ObservableProperty]
    private ObservableCollection<BackupViewModel> _backups = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing), nameof(CanUseSnapshot))]
    private BackupViewModel? _selectedBackup;

    [ObservableProperty]
    private ObservableCollection<MemberBackupItemViewModel> _backupMembers = new();

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isCreatingBackup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseSnapshot))] private bool _isRestoringBackup;

    [ObservableProperty]
    private bool _isLoadingBackups;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseSnapshot))] private bool _isLoadingMembers;

    [ObservableProperty]
    private string _backupDescription = "";

    [ObservableProperty]
    private bool _onlyRestoreMissing = true;

    [ObservableProperty]
    private int _progressCurrent;

    [ObservableProperty]
    private int _progressTotal;

    [ObservableProperty]
    private bool _showProgress;

    [ObservableProperty]
    private ComparisonResultViewModel? _comparisonResult;

    public MemberBackupViewModel(IMemberBackupService backupService, ISettingsService settingsService, ICacheService cache)
    {
        _cache = cache;
        _backupService = backupService;
        _settingsService = settingsService;
    }

    public Task InitializeAsync() =>
        _loadedGroup == CurrentGroup && SelectedBackup != null ? Task.CompletedTask : LoadBackupsAsync();

    [RelayCommand]
    private async Task LoadBackupsAsync()
    {
        ClearSnapshot();
        var revision = _revision;
        var groupId = CurrentGroup;
        _loadedGroup = null;
        try
        {
            IsLoadingBackups = true;
            Backups.Clear();
            StatusMessage = "Loading backups...";

            if (string.IsNullOrEmpty(groupId))
            {
                StatusMessage = "⚠ Please set a Group ID first";
                return;
            }

            var backups = await _backupService.GetBackupsAsync(groupId);
            if (revision != _revision || CurrentGroup != groupId) return;
            _loadedGroup = groupId;

            foreach (var backup in backups)
            {
                Backups.Add(new BackupViewModel(backup));
            }

            StatusMessage = "";
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"✗ Failed to load backups: {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to load backups");
        }
        finally
        {
            if (revision == _revision) IsLoadingBackups = false;
        }
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        if (IsCreatingBackup || IsRestoringBackup || IsBrowsing) return;
        var revision = _revision;
        LoggingService.Info("BACKUP-VM", "CreateBackupAsync called");
        try
        {
            IsCreatingBackup = true;
            ShowProgress = true;
            ProgressCurrent = 0;
            ProgressTotal = 100;
            StatusMessage = "Creating backup...";

            var groupId = _settingsService.CurrentGroupId ?? _settingsService.Settings.GroupId;
            LoggingService.Info("BACKUP-VM", $"Group ID: {groupId ?? "NULL"}");
            
            if (string.IsNullOrEmpty(groupId))
            {
                StatusMessage = "⚠ Please set a Group ID first";
                LoggingService.Warn("BACKUP-VM", "No group ID set");
                return;
            }

            var description = string.IsNullOrWhiteSpace(BackupDescription) ? null : BackupDescription;
            LoggingService.Info("BACKUP-VM", $"Starting backup with description: {description ?? "none"}");

            var result = await _backupService.CreateBackupAsync(groupId, description, (current, total) =>
            {
                if (revision != _revision) return;
                ProgressCurrent = current;
                ProgressTotal = total;
            });

            if (revision != _revision || CurrentGroup != groupId) return;
            LoggingService.Info("BACKUP-VM", $"Backup result: Success={result.Success}, MemberCount={result.MemberCount}");
            
            if (result.Success)
            {
                StatusMessage = $"✓ Backup created successfully! ({result.MemberCount} members)";
                BackupDescription = "";
                await LoadBackupsAsync();
            }
            else
            {
                StatusMessage = $"✗ Failed to create backup: {result.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"✗ Failed to create backup: {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to create backup");
        }
        finally
        {
            IsCreatingBackup = false;
            ShowProgress = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadBackupMembersAsync(BackupViewModel? backup)
    {
        if (backup == null || !Backups.Contains(backup) || IsCreatingBackup || IsRestoringBackup) return;
        var group = _loadedGroup;
        if (string.IsNullOrEmpty(group) || CurrentGroup != group) return;
        ClearSnapshot();
        var revision = _revision;
        SelectedBackup = backup;
        IsLoadingMembers = true;
        StatusMessage = "Reading saved members…";
        try
        {
            // SQLite reads can complete synchronously. Keep large snapshots off the dispatcher.
            var members = await Task.Run(() => _backupService.GetBackupMembersAsync(backup.BackupId));
            if (revision != _revision || CurrentGroup != group) return;
            if (members.Any(m => m.GroupId != group || m.BackupId != backup.BackupId))
                throw new InvalidOperationException("This backup does not match the selected group.");
            var directory = new MemberRoleDirectory(await MemberRoleDirectory.ReadCacheAsync(_cache, group));
            if (revision != _revision || CurrentGroup != group) return;
            BackupMembers = new(members.Select(m => new MemberBackupItemViewModel(m) {
                RoleNames = directory.BackupSummary(m.RoleNames, m.RoleIds)
            }));
            FilterRows();
            StatusMessage = members.Count == backup.MemberCount ? "" : "The saved count has changed. Reload the backup list.";
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"Could not read the saved members. {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to load backup members");
        }
        finally
        {
            if (revision == _revision) IsLoadingMembers = false;
        }
    }

    [RelayCommand]
    private async Task CompareWithCurrentAsync()
    {
        if (SelectedBackup == null || IsLoadingMembers || IsComparing || _loadedGroup != CurrentGroup) return;
        var revision = _revision;
        try
        {
            IsComparing = true;
            ShowMissingOnly = false;
            ComparisonResult = null;
            foreach (var member in BackupMembers) member.IsMissing = false;
            StatusMessage = "Checking the current roster with VRChat…";
            var comparison = await _backupService.CompareBackupWithCurrentAsync(SelectedBackup.BackupId);
            if (revision != _revision || _loadedGroup != CurrentGroup) return;
            if (comparison.BackupMemberCount != BackupMembers.Count)
                throw new InvalidOperationException("The saved roster changed. Reopen the backup.");
            ComparisonResult = new ComparisonResultViewModel
            {
                BackupMemberCount = comparison.BackupMemberCount,
                CurrentMemberCount = comparison.CurrentMemberCount,
                MissingMemberCount = comparison.MissingMembers.Count,
                NewMemberCount = comparison.NewMembers.Count
            };
            var missingIds = comparison.MissingMembers.Select(m => m.UserId).ToHashSet();
            foreach (var member in BackupMembers) member.IsMissing = missingIds.Contains(member.UserId);
            FilterRows();
            StatusMessage = "";
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"Could not compare members. {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to compare backup");
        }
        finally
        {
            if (revision == _revision) IsComparing = false;
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        if (SelectedBackup == null || !CanUseSnapshot || _loadedGroup != CurrentGroup) return;
        var revision = _revision;
        var backupId = SelectedBackup.BackupId;
        List<MemberBackupEntity> recipients;
        try { recipients = await _backupService.GetBackupMembersAsync(backupId); }
        catch (Exception ex) { StatusMessage = $"Could not read the saved members. {ex.Message}"; return; }
        if (revision != _revision || !CanUseSnapshot || recipients.Count != BackupMembers.Count) return;
        var groupId = recipients.FirstOrDefault()?.GroupId;
        if (string.IsNullOrWhiteSpace(groupId) || recipients.Any(m => m.GroupId != groupId) || (_settingsService.CurrentGroupId ?? _settingsService.Settings.GroupId) != groupId) { StatusMessage = "Backup does not match the selected group."; return; }
        if (!GroupInvitePresentation.Confirm(groupId, recipients.Select(m => $"{m.DisplayName} ({m.UserId})"))) { StatusMessage = "Restore invitations cancelled."; return; }
        if ((_settingsService.CurrentGroupId ?? _settingsService.Settings.GroupId) != groupId) { StatusMessage = "Group changed; restore not sent."; return; }
        try
        {
            IsRestoringBackup = true;
            ShowProgress = true;
            ProgressCurrent = 0;
            ProgressTotal = BackupMembers.Count;

            var mode = OnlyRestoreMissing ? "missing members" : "all members";
            StatusMessage = $"Restoring {mode}...";

            var result = await _backupService.RestoreMembersAsync(
                backupId,
                OnlyRestoreMissing,
                (current, total) =>
                {
                    if (revision != _revision) return;
                    ProgressCurrent = current;
                    ProgressTotal = total;
                });

            if (revision != _revision) return;
            if (result.Success)
            {
                var summary = $"✓ Restore complete!\n" +
                             $"• Invites sent: {result.InvitesSent}\n" +
                             $"• Already members: {result.AlreadyMembers}\n" +
                             $"• Rejected: {result.Failed}\n" +
                             $"• Suppressed / unknown: {result.Suppressed} (see local invitation history)";

                if (result.Errors.Count > 0)
                {
                    summary += $"\n\nErrors:\n{string.Join("\n", result.Errors.Take(5))}";
                    if (result.Errors.Count > 5)
                    {
                        summary += $"\n...and {result.Errors.Count - 5} more";
                    }
                }

                StatusMessage = summary;

                // Refresh comparison without discarding the invitation outcome report.
                await CompareWithCurrentAsync();
                if (revision == _revision) StatusMessage = summary;
            }
            else
            {
                StatusMessage = $"✗ Restore failed:\n{string.Join("\n", result.Errors)}";
            }
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"✗ Failed to restore: {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to restore backup");
        }
        finally
        {
            IsRestoringBackup = false;
            ShowProgress = false;
        }
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(BackupViewModel? backup)
    {
        if (backup == null || !Backups.Contains(backup) || _loadedGroup != CurrentGroup || IsCreatingBackup || IsRestoringBackup) return;
        if (System.Windows.MessageBox.Show($"Delete the saved backup from {backup.CreatedAt:dd MMM yyyy HH:mm} ({backup.MemberCount:N0} members)? This cannot be undone.",
            "Delete member backup", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes) return;

        if (!Backups.Contains(backup) || _loadedGroup != CurrentGroup) return;
        var revision = _revision;
        try
        {
            StatusMessage = "Deleting backup...";

            var success = await _backupService.DeleteBackupAsync(backup.BackupId);
            if (revision != _revision) return;

            if (success)
            {
                StatusMessage = "✓ Backup deleted";
                Backups.Remove(backup);

                if (SelectedBackup?.BackupId == backup.BackupId)
                {
                    ClearSnapshot();
                }
            }
            else
            {
                StatusMessage = "✗ Failed to delete backup";
            }
        }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            StatusMessage = $"✗ Failed to delete backup: {ex.Message}";
            LoggingService.Error("BACKUP-UI", ex, "Failed to delete backup");
        }
    }
}

public partial class BackupViewModel : ObservableObject
{
    [ObservableProperty]
    private string _backupId;

    [ObservableProperty]
    private DateTime _createdAt;

    [ObservableProperty]
    private int _memberCount;

    [ObservableProperty]
    private string? _description;

    public string Title => string.IsNullOrWhiteSpace(Description) ? "Member snapshot" : Description;
    public string DisplayText => string.IsNullOrEmpty(Description)
        ? $"{CreatedAt:yyyy-MM-dd HH:mm:ss} ({MemberCount} members)"
        : $"{Description} - {CreatedAt:yyyy-MM-dd HH:mm:ss} ({MemberCount} members)";

    public BackupViewModel(BackupInfo backup)
    {
        BackupId = backup.BackupId;
        CreatedAt = DateTime.SpecifyKind(backup.CreatedAt, DateTimeKind.Utc).ToLocalTime();
        MemberCount = backup.MemberCount;
        Description = backup.Description;
    }
}

public partial class MemberBackupItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _userId;

    [ObservableProperty]
    private string _displayName;

    [ObservableProperty]
    private string? _profilePicUrl;

    [ObservableProperty]
    private string? _roleNames;

    [ObservableProperty]
    private DateTime? _joinedAt;

    [ObservableProperty]
    private bool _wasReInvited;

    [ObservableProperty]
    private bool _isMissing;

    public string Roles => string.IsNullOrWhiteSpace(RoleNames) ? "—" : RoleNames;
    public string Joined => JoinedAt?.ToString("dd MMM yyyy") ?? "—";

    public MemberBackupItemViewModel(MemberBackupEntity member)
    {
        UserId = member.UserId;
        DisplayName = member.DisplayName;
        ProfilePicUrl = member.ProfilePicUrl;
        RoleNames = member.RoleNames;
        JoinedAt = member.JoinedAt;
        WasReInvited = member.WasReInvited;
    }
}

public partial class ComparisonResultViewModel : ObservableObject
{
    [ObservableProperty]
    private int _backupMemberCount;

    [ObservableProperty]
    private int _currentMemberCount;

    [ObservableProperty]
    private int _missingMemberCount;

    [ObservableProperty]
    private int _newMemberCount;

    public int Difference => CurrentMemberCount - BackupMemberCount;
}
