using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

internal readonly record struct ReviewScope(string Group, string? Actor, long Session, long Generation)
{
    internal bool Matches(MainViewModel main, IVRChatApiService api, long generation) =>
        Generation == generation && api.IsLoggedIn && !string.IsNullOrEmpty(Actor) &&
        Actor == api.CurrentUserId && Session == api.InvitationSession &&
        !string.IsNullOrWhiteSpace(Group) && Group == main.GroupId && Group == api.CurrentGroupId;

    internal static bool Confirm(string message) =>
        System.Windows.MessageBox.Show(message, "Review group action", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;
}
