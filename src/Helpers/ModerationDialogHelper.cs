using System;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

namespace VRCGroupTools.Helpers;

public static class ModerationDialogHelper
{
    public static Task<ModerationActionRequest?> ShowModerationDialogAsync(
        string actionType,
        string groupId,
        string targetUserId,
        string targetDisplayName)
    {
        try
        {
            if (actionType is "ban" or "kick" && !ActionReview.Confirm(
                actionType == "ban" ? "Review ban" : "Review kick", groupId,
                [$"{targetDisplayName}  ·  {targetUserId}"], "Continue to review the reason before submitting."))
                return Task.FromResult<ModerationActionRequest?>(null);
            var moderationService = App.Services.GetRequiredService<IModerationService>();
            var apiService = App.Services.GetRequiredService<IVRChatApiService>();
            
            var viewModel = new ModerationDialogViewModel(
                moderationService,
                groupId,
                actionType,
                targetUserId,
                targetDisplayName,
                apiService.CurrentUserId ?? "unknown",
                apiService.CurrentUserDisplayName ?? "Unknown"
            );
            
            var dialog = new ModerationDialogView
            {
                DataContext = viewModel,
                Owner = Application.Current.MainWindow
            };
            
            var result = dialog.ShowDialog();
            
            if (result == true && viewModel.DialogResult)
            {
                return Task.FromResult<ModerationActionRequest?>(viewModel.Request);
            }
            
            return Task.FromResult<ModerationActionRequest?>(null);
        }
        catch (Exception ex)
        {
            LoggingService.Error("MODERATION-HELPER", $"Failed to show moderation dialog: {ex.Message}");
            return Task.FromResult<ModerationActionRequest?>(null);
        }
    }
    
    public static async Task<bool> ExecuteModerationActionAsync(
        string groupId,
        ModerationActionRequest request,
        IVRChatApiService apiService,
        IModerationService moderationService, Func<bool>? valid = null)
    {
        var target = request.TargetUserId;
        var action = request.ActionType;
        var actor = apiService.CurrentUserId;
        var session = apiService.InvitationSession;
        var name = apiService.CurrentUserDisplayName ?? "Unknown";
        bool Current() => request.TargetUserId == target && request.ActionType == action && apiService.IsLoggedIn && apiService.CurrentGroupId == groupId &&
            actor == apiService.CurrentUserId && session == apiService.InvitationSession && (valid?.Invoke() ?? true);
        if (!Current() || string.IsNullOrEmpty(actor)) return false;
        try
        {
            var result = await moderationService.ExecuteAsync(groupId, request, actor, name,
                () => apiService.DispatchModerationAsync(groupId, target, action, Current));
            return result == ModerationOutcome.Confirmed;
        }
        catch (Exception ex)
        {
            LoggingService.Error("MODERATION", $"Failed to execute moderation action: {ex.Message}");
            return false;
        }
    }
}
