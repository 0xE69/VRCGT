# VRCGT Companion

Open **Companion** in the title bar after signing in. It stays open alongside the group workspace. Switching groups or signing out closes it. Open **Settings** in Companion to choose what runs. Monitoring, public presence, desktop launches, photo tagging and recovery are optional. Closing Companion stops these features.

## Library and search

- Choose **Sync friends** for the current online and offline lists. Select a row to send a friend request, unfriend, invite to the current room, save a Discord name or write a memo. Confirm the account ID before changing a friendship.
- Choose **Sync groups & favourites** or **Sync my avatars** to import lists. A favourite without a display name shows its ID until you look it up. The star and **Remove locally** affect only this workspace.
- Type a name in Find for fuzzy matches. **Ctrl+K** also includes the stored library. Paste a VRChat URL or ID and choose **Look up ID** to save an accessible profile. **Search VRChat** looks up names in the selected category. All covers users, worlds and groups. Avatar searches use your own accessible list. Choose a result to keep it.
- Open an owned world or avatar and choose **Edit creator details** to change the name, description or PNG cover. A gallery upload and a cover update are separate requests. Review your image for sensitive content and metadata first. A gallery copy can remain if VRChat rejects the update. Account permissions and gallery availability apply.

## Activity, privacy and history

**Settings → Refresh inbox** enables minute-by-minute notification checks and online friend samples every two minutes. Online observations include only fields returned by VRChat. Friend locations retain a world ID or a private indicator, with no private join parameters. A reported avatar or thumbnail identifier can change without the person changing avatars. Refresh the full friends list to detect removals. Missing data and service outages can cause gaps.

The heatmap counts online samples by local weekday and hour. Hover a square for the count. The peak is the busiest observed hour. The friendship date appears only when supplied. First seen is the first local observation. Shared time counts consecutive samples in the same local visit using exact user IDs. Names, notes, dashboards, settings and the newest 1,500 feed events are saved per account in the workspace SQLite database. Anyone with a readable copy of that database can access them.

## Dashboards and notifications

Choose a layout, enter a new dashboard name and select **Save layout**. Reusing a name replaces its layout. Choose three panels, a wide upper panel or a single widget. Filter Feed and Game log by comma-separated event names or keywords. **Time** and **Details** control the corresponding columns. The instance widget shows the currently observed roster.

**Inbox** shows the latest notification page. Refresh manually or enable monitoring. Select **Dismiss** to remove a notification after confirmation. Select a friend request to accept it or an invitation to see its room address and confirm joining. Send invitations from a user row in Library. Use the account button at the top to reach social presets. Save a status with a description and choose **Apply status** to review it before sending.

The title bar and login window check [VRChat service status](https://status.vrchat.com/) every two minutes. Unknown means the service status could not be verified.

## Live room and photos

**Live room** uses a running VRChat process and the current local output log. Counts and join times depend on available events. Video links appear when playback URLs are logged during monitoring. The list clears on a room change. URLs may contain private parameters. Review them before sharing. The saved feed contains only the host.

Choose a PNG folder in Settings to watch new photos, or select **Tag a photo** in Live room to tag an existing PNG with the current world. A separate copy appears in a VRCGT subfolder. Its PNG Description contains the world name and profile URL. Existing copies are never overwritten. The original is preserved, including any existing metadata.

## Discord, headset and desktop

Enable Discord Rich Presence in the main app and enter your Discord application ID. Opt in to room sharing in Companion. Only a confirmed public room with a simple public address can supply a join button. Discord receives the world name, available thumbnail and observed player count. Thumbnail rendering depends on the Discord client.

Use **Pop out live feed** to set comma-separated event or name filters. **Toggle SteamVR feed** shows the latest six matching items in a connected headset. Start SteamVR first. Toggle again or close Companion to stop. Use **OpenVR licences** for the library notices.

**Add local app** selects an executable on a fixed drive. Choose only trusted applications. Windows protects the approved list for your account. Enable launch before starting VRChat. An already-running game does not trigger a launch. Optional crash recovery treats a nonzero process exit as abnormal. A forced exit can look like a crash. Recovery makes at most one automatic launch per Companion session into the last verified public room. It never rejoins private rooms automatically.

## Transfer and moderation

**Export library** writes an unencrypted JSON file with saved names, IDs, notes, Discord names, friend flags and favourites. Keep it private. **Import library** merges non-conflicting fields and stars locally. Imported friend flags cannot establish a VRChat friendship. Imports do not restore sessions, grant permissions or start programs.

**Import favourite groups** accepts one group ID or URL per line and stars it locally.

For group bans, prepare a text file with one user ID or profile link per line. Import it for review. Select a row, check the resolved identity and current group, then use the existing moderation confirmation dialog. Importing alone sends no bans. Closing Companion discards the review list.
