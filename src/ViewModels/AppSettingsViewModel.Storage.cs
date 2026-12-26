using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VRCGroupTools.Data;

namespace VRCGroupTools.ViewModels;

public partial class AppSettingsViewModel
{
    private readonly WorkspaceDatabase _workspace = App.Services.GetService<WorkspaceDatabase>() ?? WorkspaceDatabase.Current;
    public string DatabasePath => _workspace.DatabasePath;
    public string DatabaseName => Path.GetFileName(DatabasePath);
    public string RestartNotice => string.Equals(DatabasePath, _workspace.NextPath, StringComparison.OrdinalIgnoreCase)
        ? "" : $"After restart VRCGT will use {_workspace.NextPath}. Further changes here stay in the current file.";
    [ObservableProperty] private bool _storageBusy;
    [ObservableProperty] private string _storageStatus = "";

    private async Task RunStorageAsync(Func<string> operation)
    {
        if (StorageBusy) return;
        StorageBusy = true;
        StorageStatus = "Checking database…";
        try
        {
            StorageStatus = await Task.Run(operation);
            OnPropertyChanged(nameof(RestartNotice));
        }
        catch (Exception ex) { StorageStatus = $"Database operation failed. {ex.Message}"; }
        finally { StorageBusy = false; }
    }

    [RelayCommand]
    private Task BackupDatabaseAsync() => RunStorageAsync(() => "Verified backup saved to " + _workspace.Backup());

    [RelayCommand]
    private Task VerifyDatabaseAsync() => RunStorageAsync(() =>
    {
        WorkspaceDatabase.Verify(DatabasePath);
        return "SQLite integrity and VRCGT schema checks passed.";
    });

    [RelayCommand]
    private async Task ExportDatabaseAsync()
    {
        var save = new SaveFileDialog
        {
            Filter = "SQLite database (*.db)|*.db", FileName = $"VRCGT-{DateTime.Now:yyyyMMdd-HHmmss}.db",
            Title = "Export a private copy to a new file", OverwritePrompt = false
        };
        if (save.ShowDialog() == true)
            await RunStorageAsync(() => "Verified copy exported to " + _workspace.Export(save.FileName));
    }

    [RelayCommand]
    private async Task SelectDatabaseAsync()
    {
        var open = new OpenFileDialog { Title = "Choose a trusted VRCGT working copy", Filter = "SQLite database|*.db;*.sqlite" };
        if (open.ShowDialog() != true) return;
        if (string.Equals(DatabasePath, open.FileName, StringComparison.OrdinalIgnoreCase))
        {
            await CancelDatabaseSwitchAsync();
            return;
        }
        if (StorageBusy) return;
        StorageBusy = true;
        string report;
        try
        {
            var path = open.FileName;
            report = await Task.Run(() => new VRCGroupTools.Services.RecoveryService(_workspace).CompareWorkingCopy(path));
            StorageStatus = report;
        }
        catch (Exception ex) { StorageStatus = $"Database comparison failed. {ex.Message}"; return; }
        finally { StorageBusy = false; }
        var summary = string.Join("\n", report.Split('\n').Take(6));
        if (MessageBox.Show($"{summary}\n\nUse this file as your writable database after restart?\n\n{open.FileName}\n\n" +
            "Choose only a trusted working copy. A restored snapshot may have older permissions, automation settings and invite history. " +
            "Later changes here will not be merged. Your current database will be backed up first.",
            "Switch database", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunStorageAsync(() =>
        {
            WorkspaceDatabase.Verify(open.FileName);
            var backup = _workspace.Backup();
            _workspace.SelectForRestart(open.FileName);
            return "Current database backed up to " + backup;
        });
    }

    [RelayCommand]
    private Task CancelDatabaseSwitchAsync() => RunStorageAsync(() =>
    {
        _workspace.SelectForRestart(DatabasePath);
        return "Keeping the current database.";
    });
}
