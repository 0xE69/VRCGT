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
    internal static async Task<bool> CheckBanAsync(IVRChatApiService api, GroupBanTarget target)
    {
        var proof = await GroupBanWorkflow.InspectAsync(api, target);
        if (!proof.Allowed) MessageBox.Show(proof.Reason, "Ban unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
        return proof.Allowed;
    }

    public static async Task<ModerationActionRequest?> ShowModerationDialogAsync(
        string actionType,
        string groupId,
        string targetUserId,
        string targetDisplayName)
    {
        try
        {
            var apiService = App.Services.GetRequiredService<IVRChatApiService>();
            var scope = GroupSession.Capture(apiService,groupId);
            if (!scope.Matches(apiService)) return null;
            var evidence = "Continue to review the reason before submitting.";
            if (actionType == "ban")
            {
                var proof = await GroupBanWorkflow.InspectAsync(apiService,
                    new(groupId,targetUserId,targetDisplayName,apiService.CurrentUserId ?? ""));
                if (!proof.Allowed)
                {
                    MessageBox.Show(proof.Reason, "Ban unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
                    return null;
                }
                evidence = $"{proof.Reason} · Checked now. Permissions will be checked again before sending.";
            }
            if (!scope.Matches(apiService)) return null;
            if (actionType is "ban" or "kick" && !ActionReview.Confirm(
                actionType == "ban" ? "Review ban" : "Review kick", groupId,
                [$"{targetDisplayName}  ·  {targetUserId}"], evidence))
                return null;
            if (!scope.Matches(apiService)) return null;
            var moderationService = App.Services.GetRequiredService<IModerationService>();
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
            
            if (result == true && viewModel.DialogResult && scope.Matches(apiService))
            {
                return viewModel.Request;
            }
            
            return null;
        }
        catch (Exception ex)
        {
            LoggingService.Error("MODERATION-HELPER", $"Failed to show moderation dialog: {ex.Message}");
            return null;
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
            if (action == "ban" && (!await GroupBanWorkflow.CanBanAsync(apiService,
                new(groupId, target, request.TargetDisplayName, actor)) || !Current())) return false;
            var result = await moderationService.ExecuteAsync(groupId, request, actor, name,
                () => apiService.DispatchModerationAsync(groupId, target, action, Current));
            if (result == ModerationOutcome.Confirmed && action is "kick" or "ban" && !request.IsInstanceAction)
            {
                try { await App.Services.GetRequiredService<ICacheService>().EditCachedMemberAsync(groupId,target); }
                catch (Exception error)
                {
                    LoggingService.Error("Members",error,"Could not update the saved roster");
                    MessageBox.Show("VRChat confirmed the action. The local roster could not be updated. Pause invitations and refresh Members.", "Roster unavailable");
                }
            }
            if (result == ModerationOutcome.Uncertain)
                MessageBox.Show("An unconfirmed action needs review. Open Activity Centre → Pending actions before retrying.", "Review moderation", MessageBoxButton.OK, MessageBoxImage.Information);
            return result == ModerationOutcome.Confirmed;
        }
        catch (Exception ex)
        {
            LoggingService.Error("MODERATION", $"Failed to execute moderation action: {ex.Message}");
            return false;
        }
    }
}
