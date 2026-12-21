# Changelog

The entries describe changes by version. Check [GitHub Releases](https://github.com/0xE69/VRCGT/releases) for published downloads and [the update guide](docs/UPDATE-RELEASE.md) for automatic updates.

## [1.4.1] - 2026-12-21

- Switching group or signing out clears moderation selections and pending role changes. Clearing role filters now selects zero roles.
- Badge Scanner separates unknown verification from confirmed negatives and stops on throttling.
- Posts and bans keep their last complete results on refresh errors. Deleting a post and lifting a ban require confirmation.
- Busy groups can catch up across multiple audit pages. Stop all also closes Companion, and media links follow the latest room.
- Recovery shows backup disk usage. Optional rotation keeps ten scheduled copies after verification. Manual and pre-removal copies are excluded.
- Reduced API response logging and skipped unchanged Companion saves.

## [1.4.0] - 2026-12-21

- Open [Companion](docs/COMPANION.md) for your social library, activity heatmaps, customizable dashboards, inbox, status presets, creator tools and reviewed imports.
- View live players and logged media. Optionally tag photo copies, enable public room presence, display a SteamVR feed, launch selected desktop apps and recover from a crash.
- Renew a remembered Bulk Inviter account with a verification code when VRChat permits it. Full expiry still requires signing in.
- Search the library from Ctrl+K and see service interruptions at login.

## [1.3.3] - 2026-12-20

- In **Discord → Webhook setup**, click **Test webhook** for a shared destination or **Test** beside any category. Send a test message immediately, even with audit polling paused.
- VRCGT checks the message ID returned by Discord and shows the result without revealing the webhook URL. Changing groups or editing a destination cancels pending test retries.

## [1.3.2] - 2026-12-20

- **Discord → Webhook setup** now has **Use for all categories**. Copy one webhook to all eight categories for the active group while keeping your event choices.
- Enable **Instance Kick** and **Instance Announcement** under **Instances**. Both start off. Instance announcements include the title and message when available.
- VRCGT honours Discord's HTTP 429 cooldown and retries up to three times. Audit polling continues while a notification waits.

## [1.3.1] - 2026-12-20

- Fix a startup crash after upgrading profiles with an existing encrypted workspace. VRCGT now keeps those records and their revision history intact and imports settings and schedules into a separate table in the same SQLite database.
- The first upgrade takes a database backup before migration. Verification, export and restart use the same settings table. Existing v1.3.0 databases continue to work without conversion.

## [1.3.0] - 2026-12-20

- Bulk Inviter pauses all selected accounts for 72 minutes when any sender hits a rate limit. Longer server cooldowns take priority. Keep VRCGT open to resume automatically or choose Stop to cancel.
- Restore roles for selected members of a Kill Switch snapshot and renew individual Bulk Inviter sign-ins.

- Open **Operations** for member history, staff goals and leave, local safety reports, analytics, live room review, security simulation and local automation.
- Review sending accounts, check group invite permission and renew individual logins. Configure optional encrypted workspace backups and recover to a separate database.
- Press **Ctrl+K** to find pages and loaded members or change density. Toggle the sidebar and resize grid columns. See [Group operations](docs/OPERATIONS.md) for data sources and limits.

## [1.2.11] - 2026-12-15 (local preview)

- **Bulk inviter → Sending accounts** now has **Sign in again** for each additional account. Complete any requested verification without removing the account or losing its selection, timer or sent count.
- **Kill switch → Restore roles** lists users for each saved snapshot. Search by name or ID, select users and adjust individual roles. All checkboxes start clear.
- Review the exact users and roles before restoring. VRCGT saves each successful assignment and leaves failed roles selected for review.

## [1.2.10] - 2026-12-14

- Members shows role names in the filter, roster and profile. The new profile window includes a readable user ID, a copy button and group details.
- Open **Member backup → View members** to search a saved roster locally. Use **Compare with live group** to check for missing members.
- Dashboard, Audit logs and Activity centre explain failed group requests. Private reports retain HTTP status codes and the affected feature without including request URLs.
- Add group accepts VRChat group links and checks the returned group before saving it.

## [1.2.9] - 2026-12-14

- Open [World Explorer](docs/WORLD-EXPLORER.md) in Instance creator to browse 24 illustrated themes, popular worlds or a random theme.
- Filter six suggestions at a time by capacity or Quest support. Save worlds locally for the selected group and use **For you** to find other worlds with similar creator tags.
- Choosing a world fills the current draft and preserves the instance options. Name search and world ID lookup remain available.

## [1.2.8] - 2026-12-14

Upgrading from 1.2.5 includes the changes below from both local previews. Close other copies of VRCGT before the first launch while the [SQLite workspace](docs/INSTANCE-HISTORY-AND-STORAGE.md) is upgraded.

- Added [private bug reports](docs/PRIVATE-REPORTS.md) from the sidebar, sign-in window and Settings. Review a description and optional sanitized diagnostics before saving a file for private delivery.
- Added an owner-only local report reader. The public application contains only the recipient public key. No automatic uploads or public issue submissions.
- Fixed a launch failure in the self-contained .NET 11.0.1 build and added a packaged WPF text rendering test.

## [1.2.7] - 2026-12-14 (local preview)

- Updated the self-contained Windows build and all ten test projects to .NET 11. The preview bundles .NET 11.0.1, including the December security update.
- Upgraded Entity Framework Core SQLite and Microsoft dependency injection to 11.0.1. Settings now shows the running .NET version under **About VRCGT**.
- Added release checks for the embedded runtime and transitive NuGet advisories. See [Microsoft's December servicing announcement](https://devblogs.microsoft.com/dotnet/dotnet-and-dotnet-framework-december-2026-servicing-updates/).

## 1.2.6 local preview - 2026-12-14

- Added [Instance history](docs/INSTANCE-HISTORY-AND-STORAGE.md) with audit openers, open and close times, world details, observed joins and filters by room, host, player or status.
- **Quick reopen** prepares a fresh draft for review in Instance creator. Changing groups clears previous plans.
- Unified workspace settings, calendar drafts, announcement history and publication records in SQLite. Added automatic pre-migration snapshots, verified backups, export, integrity checks and database selection on restart.
- Removed sample player names and targets from audit request diagnostics.

## [1.2.5] - 2026-12-13

- VRCGT now opens on the [Dashboard](docs/DASHBOARD-AND-ACTIVITY.md). Check membership, online users, occupancy, pending requests, unresolved incidents and API availability. Explore membership, online, join and departure charts over seven or 30 days.
- Added **Activity centre** with per-service controls, session history, next checks and a confirmation step for **Stop all automation**. Open a row's workspace to review settings before starting a new run.
- Audit polling stays paused across navigation. Stopping a monitor prevents late responses from triggering new automatic approvals, audit enforcement or audit webhook deliveries.
- Added update staging checks from 1.2.4.
- Kept valid hourly readings when a later response omitted one count. SQLite source errors and incomplete Discord preview checks now appear in Activity centre.

## [1.2.4] - 2026-12-13

- Added [Staff & safety](docs/STAFF-AND-SAFETY.md). Choose roles and individual members per group. Review observed attendance, hosting time, coverage and room lifetimes for today, seven days or 30 days.
- Select a person to inspect individual visits or rooms opened. The report updates once a minute while the group is selected. Export a CSV summary or clear the group's local visit history.
- Added an optional avatar watchlist with local notes and an on-demand scan for exact avatar ID references. A match cannot identify the wearer or diagnose a crash. It triggers no moderation actions.
- Added update staging checks from 1.2.3.

## [1.2.3] - 2026-12-13

- Added a per-group [opener whitelist](docs/AUTO-CLOSER.md) to Auto closer. Use **Add me** or find other members. With a whitelist in place, unverified instances stay open until the creator can be identified. Manual closing is still available.
- Auto closer also reads the age gate from the instance location when the group listing omits the field. Changing groups stops the previous check.
- [Bulk inviter](docs/AUTO-INVITE.md#bulk-inviter) keeps its SQLite tab, source and running session as you navigate. The sidebar shows **Running** until the run ends.
- Added update staging checks from 1.2.2.

## [1.2.2] - 2026-12-13

- Fixed preemptive bans counting toward the regular group ban limit when VRChat only identifies them in the audit description. VRCGT also recognises its own role removals so they do not cause another incident.
- Automatic role removal now requires confirmation for the selected group and account. Existing installations start in alert-only mode if monitoring was enabled. **Security → Recent incidents → Restore permissions** previews missing roles and saves recovery progress. [Review an incident](docs/DISCORD-AND-AUDIT.md#security-incidents-and-role-recovery)

- Added **Member history** directly below the banner in **Group info**. The graph uses public VRC Search observations. The card shows members, online members, public posts, average daily growth over 90 days and the source scan date. **Refresh statistics** requests newer figures independently of the profile. Saved figures are reused for 12 hours. [Graph and refresh controls](MANAGED-GROUP-REFRESH.md)
- **Members** reuses the selected group's SQLite roster. Successful role edits, kicks and bans in this view update the saved copy. An interrupted refresh preserves the previous complete roster.
- **Discord → Webhook setup** labels each category URL and explains how to obtain it. **Audit logs** adds distinct colours and marks for joins, leaves and moderation actions. [Setup and examples](docs/DISCORD-AND-AUDIT.md)
- Added **Support** links to the sign-in window, workspace footer and Settings.
- Extended offline checks for SQLite persistence, incomplete member downloads and staging the portable update from 1.2.1. [Verification](docs/RELEASE-VERIFICATION.md)

## [1.2.1] - 2026-12-12

- Redesigned the 17 workspace sections, all five Inviter Hub modes and the sign-in, review, profile and update dialogs. Compact layouts give more space to member lists and keep actions near the relevant fields.
- Badge Scanner now fits eight full results in the compact preview, displays unknown results separately, and adds matching rows as the scan runs. Selection counts include other filters and reset when cached results load.
- Corrected overlapping labels, clipped text, dark theme contrast and download progress visibility. Updated the interface review to cover 127 WPF renders.
- Added a packaged update check from v1.2.0 alongside the earlier supported versions.

## [1.2.0] - 2026-12-12

- Redesigned every workspace section and dialog with a shared slate/violet visual system, grouped navigation, clear action hierarchy, readable tables, native vector icons and responsive scrolling. Added a community overview, compact Inviter Hub mode navigation, clearer instance/event workflows and persistent settings save actions.
- Light/dark mode and primary/secondary color choices now apply across the application. Added high-resolution offline screen renders, navigation/zoom checks and contracts protecting existing commands, controls and handlers.
- Audit transport, timeout, authentication, permission and rate-limit failures now display an error instead of a false “No new logs” success. Cached history is preserved, Retry-After is honored, and later polling can recover.
- Main login now explains email/authenticator/recovery verification correctly, offers supported verification methods and accepts recovery codes without a six-digit restriction. Corrected backup/join-request button state bindings, settings links and update-dialog clipping.
- Existing shared invite history, SQLite scans, separate account timing, confirmation flows and rate-limit stops are retained. App, assembly, file, installer and update artifacts are synchronized at 1.2.0.

## [1.1.42] - 2026-12-12

- Each Bulk Inviter account independently picks a random 19–33-second interval between invitations. Additional pauses occur after independently selected counts: 21–33 successful invites add 30–50 seconds, 73–102 add 50–160 seconds, and 150–192 add 200–260 seconds. All ranges include both endpoints.
- Every pause rule picks a fresh invite-count threshold and duration when it triggers. Overlapping pauses add together; each account retains its own counters and cooldown across scans and stop/start. Skipped users add no delay or successful-invite count, and rate-limit stops remain in place.
- Updated displayed timing and offline regression checks for random boundaries, resampling, overlapping pauses, independent account timers and skips. App, assembly, file and installer versions are synchronized at 1.1.42.

## [1.1.41] - 2026-12-12

- Fixed email 2FA being reported as unsupported when VRChat returns `emailOtp`. Main login and additional Bulk Inviter accounts normalize supported method names, and verification selects the correct email endpoint without falling back to authenticator verification.
- The additional-account window displays Email code, Authenticator app or Recovery code and explicitly asks for the emailed code when appropriate. Invalid codes leave the email challenge available for retry.
- Added offline HTTP-flow and rendered-control regression checks for email-only challenges, casing variants, failed-code retry, main login and unknown-method rejection. Release versions are synchronized at 1.1.41.

## [1.1.40] - 2026-12-12

- Bulk Inviter has a Sending accounts section with Add VRChat account, login/2FA, remember, select-all, clear-selection and remove controls. There is no fixed account-count limit. Additional accounts use independent sessions without replacing the main app login; remembered session cookies use Windows DPAPI storage and passwords are not saved by this feature.
- Selected accounts send concurrently to different recipients from one shared text/SQLite queue. Each account keeps its own 28–39-second timer and 23/50/94-invite pause counters. Skipped users add no random delay, and all accounts use the existing shared Invite Hub journal to prevent duplicate invitations.
- Per-account send counts/status and a Sender result column identify the sending account. SQLite continues checking every 60 seconds while any account is paused. Restored accounts require selection before use, and each additional/parallel sender's group invite permission is checked before a run.
- Stop, account/group/filter changes, uncertain outcomes, access failures and observed rate limits stop the batch. Added offline coverage for 50 concurrent workers, separate timers, persistent sessions, duplicate accounts, 2FA, account changes and rendered account controls. Release versions are synchronized at 1.1.40.

## [1.1.39] - 2026-12-11

- Bulk Inviter checks shared history, identity, filters and membership before applying invite pacing. Skipped users do not add a random delay or increment successful-invite milestones, for both text lists and SQLite monitoring.
- A cooldown already earned by the previous invite remains due before the next eligible invite. The 28–39-second spacing and additional 23/50/94-invite pauses remain unchanged; normal API throttling still applies to lookups.
- Added regression coverage for skipped-only batches and mixed SQLite queues, including preserving a pending milestone pause. Release versions are synchronized at 1.1.39.

## [1.1.38] - 2026-12-11

- Bulk Inviter now waits a random 28–39 seconds between invitations for both text lists and SQLite monitoring. The additional pauses remain 130 seconds every 23 successful invites, 60 seconds every 50, and five minutes every 94; overlapping pauses add together.
- Updated the displayed timing and existing pacing regression checks. App, assembly, file and installer versions are synchronized at 1.1.38.

## [1.1.37] - 2026-12-11

- Auto-update now displays download progress, received/total bytes and verification status, with a Cancel button. Slow downloads no longer leave startup with an empty screen and a single log line.
- Download bodies stop after 30 seconds without data, and the overall transfer has a ten-minute deadline. Cancellation, incomplete responses and failed verification retain the installed application; partial ZIPs are removed and startup can continue.
- Progress is written to the application log. Verification and extraction run off the UI thread, and the replacement helper starts hidden.
- Added regression coverage for stalled bodies, cancellation, progress totals and truncated downloads. Release and installer versions are synchronized at 1.1.37.

## [1.1.36] - 2026-12-11

- Bulk Inviter can monitor a selected SQLite database, table and user-ID column. It scans immediately and every 60 seconds, adding new users to a FIFO queue while invitations and cooldowns continue independently.
- All recipients use the existing shared Invite Hub ledger: users already invited to the selected group, pending/unknown attempts and automatic failed retries are skipped. Source databases are opened read-only, and temporary SQLite locks retry at the next scan.
- Bulk invitations now wait a random 6–13 seconds between attempts, plus 130 seconds every 23 successful sends, 60 seconds every 50, and five minutes every 94. Overlapping pauses add together; counts and pending waits continue across scans and stop/start in the same view.
- Added Start/Stop controls, source selectors, queue scan status, and shared-history outcome rows. Existing age/trust filters remain available; account/group/filter changes, logout or Stop end monitoring. Switching pages keeps the queue running. No invitations start merely from selecting a database.
- Added offline SQLite/WAL, timing, queue, shared-ledger, cancellation and compiled UI regression checks. Release versions and auto-update packages are synchronized at 1.1.36.

## [1.1.35] - 2026-12-11

- Security monitoring counts each audit event once across polls and restarts, using the original event timestamp and each action's configured window. Repeated responses no longer inflate ban counts or repeatedly remove roles.
- Audit parsing and historical downloads no longer trigger moderation. Security checks are awaited during live polling, independent of Discord notification age, and recognize member-role and instance moderation events.
- Upgrade preserves legacy security records for review but excludes records without audit IDs from automatic enforcement. Existing incidents and previously removed roles remain available for manual review; the update does not automatically restore roles.
- Security alerts correctly report roles removed during the incident. Added offline regression coverage for duplicate polling, concurrency, restart, migration, timestamps and genuine threshold enforcement.
- App, assembly, file, installer and release package versions are synchronized at 1.1.35; portable ZIP/checksum and updater compatibility are verified before release.

## [1.1.34] - 2026-12-08

- Discord Notifications now sends new audit events to the selected group's category webhooks even when the global webhook is blank. Invite and join request events use Invite & Join Events. Member role assignments and removals use Member Events.
- Switching groups reloads the webhook fields and event selections. The page identifies missing destinations, and the console reports successful, failed and skipped deliveries separately.
- Duplicate audit entries are filtered before sending. Cached history stays local.

## [1.1.33] - 2026-12-07

- Game History Inviter opens on a list of instance IDs, most recent first. Each row has an **Invite from this instance** button. Expand the ID to choose individual people.
- The full history is available under **All people**. Switching views clears selections. The instance list blocks automatic invitations across the whole history when nothing is selected.

## [1.1.32] - 2026-12-07

- Open **Instances** at the bottom of Game History Inviter to browse people by instance ID. Review everyone eligible in one instance or select people across several instances. Filters and duplicate protection apply to both options.
- Manual Game History batches now use the same 6–19 second waits and 33-second breaks after every 50 successful sends as Auto Invite. Membership checks and server cooldowns can extend those waits.

## [1.1.31] - 2026-12-07

- Game History Inviter now has a saved **Current instance only** option for manual and automatic invitations. Changing rooms, disconnecting or rejoining stops a batch limited to that visit.
- **Clear history** removes all local encounters after confirmation. It keeps the original log files, saved invitation results and duplicate protection. Existing log entries stay cleared after refresh and restart.

## [1.1.30] - 2026-12-06

- Logout opens a fresh sign-in form, clears authentication cookies across all paths and stops group polling and invitations. Each sign-in refreshes the account name and picture. Use `--switch-account` to open a blank form on startup.
- Turning off Remember Me removes saved credentials and the cached login session. Login diagnostics omit passwords, verification codes and authentication response bodies.
- Auto Invite stops on a VRChat HTTP 429 and records the invitation as unsent. A new confirmation is required to resume after the server cooldown.

## [1.1.29] - 2026-12-06

- Auto Invite now pauses for 33 seconds after every 50 successful invitations. Other waits remain random from 6 to 19 seconds. The confirmation, activity log and Game History instructions share the same timing description.

## [1.1.28] - 2026-12-06

- After an ambiguous 403, check the acting account's current invite permission for the exact group before proceeding to another recipient. A denied invitation is never automatically retried. Missing or unverifiable permission stops the run.

## [1.1.27] - 2026-12-06

- A recipient-specific refusal now skips just that recipient. Authentication failures and unrecognised permission errors still stop Auto Invite.
- When resuming, count prior successful invitations in the group ledger towards the next ten-invite break.

## [1.1.26] - 2026-12-06

- Fixed group invitations failing before dispatch on profiles with additional journal columns in the invitation ledger. Existing history and journal fields are preserved.
- Keep the history confirmation above the active window after sign-in.

## [1.1.25] - 2026-12-06

- Game History Inviter processes the complete confirmed list in order. An individual rejection or uncertain result no longer strands later recipients. Previously attempted invitations remain protected against automatic retries.
- Auto Invite waits a random 6–19 seconds between invitations and at least 33 seconds after every 10 successful sends. Checks and server backoff can extend the delay.
- Game Log links directly to Auto Invite. The activity view reports checked, sent, skipped and unsuccessful totals.

## [1.1.24] - 2026-11-25

- Game Log and Game History Inviter now read every available local VRChat output log, including timestamped `Debug` joins. Encounters persist across room changes, client restarts and log removal. The previous 1,000-user cap is removed.
- Game History Inviter loads when opened. Select individual recipients or use Select All for manual group invitations. Auto Invite confirms the checked recipients or, with no selection, the filtered list and optional future encounters.
- Manual invitation batches show membership checks, pacing, HTTP status, per-recipient outcomes and totals in the console. The local group invitation history records delivery outcomes across restarts.
- The Windows updater can load its built-in PowerShell commands when launched from a custom shell environment.

## [1.1.23] - 2026-11-08

- Extended group invitations to people in saved encounter history after leaving an instance or closing the client. The confirmation identifies the group, account, filters and scope of future encounters.
- Added exact identity checks, explicit handling for unknown membership and shared invitation records that survive restarts. Uncertain and pending attempts remain blocked.
- Separated historical group invitations from friend invitations that require a current instance. [Inviter hub](docs/AUTO-INVITE.md)

## [1.1.22] - 2026-11-08

- Fixed room detection for both supported join sequences. A name-only intermediate event preserves the pending destination until the client confirms the join.
- Added a bounded initial log scan and incremental reads. Starting a new transition, disconnecting or replacing the log invalidates the previous destination.
- Added synthetic regression cases for supported markers and incomplete transitions. [Instance tests](tests/InstanceInviteTests/README.md)

## [1.1.21] - 2026-11-07

- Added an opt-in group invitation workflow with confirmation and explicit session checks. This version used API presence checks to corroborate local discovery. Version 1.1.23 introduced the history-based workflow.
- Rechecked the acting account, authentication session and current instance before sending friend invitations. Session changes stop the remaining batch.
- Added stable release selection, package validation, backup and rollback to the updater. Added a portable ZIP and compatibility checks for the legacy updater. [Update guide](docs/UPDATE-RELEASE.md)

## [1.1.20] - 2026-11-07

- Introduced local calendar and news drafts with separate approval for each publication. The preview shows the group, account, audience, schedule, content and artwork.
- Added persistent records for artwork and publication outcomes, including partially completed and uncertain requests.
- Added per-group Discord announcements for verified public instances with destination checks, message review and duplicate protection. [Scheduling and delivery](docs/SCHEDULER-WEBHOOK-AUDIT.md)

## [1.1.19] - 2026-10-31

### Added

- Friend Manager: **Invite to Current Instance** for explicitly selected friends, independent of group configuration; the existing **Invite to Group** action remains.
- Confirmation shows the destination world, instance number, and recipient count (including selected friends hidden by filters). No invites are sent while loading friends.
- Cancellable, paced batches with per-friend Sent / Failed / Unknown / Not sent results. Sent and uncertain recipients are deselected to avoid accidental duplicate retries.

### Safety

- Current-instance detection requires a single running VRChat process, a fresh log from that process session, and a completed join. Missing, stale, disconnected, or transitioning sessions fail closed.
- The destination is pinned before confirmation and refreshed before every recipient, including after API pacing immediately before dispatch. Instance changes abort the rest of the batch rather than retargeting it.
- No private location strings or response bodies are logged by the new workflow. An in-flight request cannot be recalled; transport errors are reported as unknown rather than assumed failures.

### Verification

- Added a package-free executable test harness referencing the actual WPF project, using controlled log files, fake HTTP handlers, and a compiled-view/DI smoke test. Run instructions and limitations are in `tests/InstanceInviteTests/README.md`.
- Version 1.1.19 is synchronized across the application, assembly metadata, and installer.

---

## [1.1.17] - 2026-10-30

- Fixed a background refresh crash in Auto closer by updating the instance list on the WPF dispatcher.
- Added a ten-minute cooldown for successfully closed instances that still appear in the API response.
- Documented a console font limitation affecting some Unicode group names.

## [1.1.16] - 2026-10-30

- Fixed manual and automatic instance closure by passing both the world and instance identifiers to the close operation.

## [1.1.15] - 2026-10-30

### Fixed

- **Auto Closer — group instance regions**: split the single "US" checkbox into **US West** and **US East** (VRChat reports `us_west` / `us_east`, not a single `us`). The old exact-match check never matched, so US group instances were being wrongly auto-closed. Region matching is now normalized (`us_west` / `us-west` / `US West` all compare the same), and a legacy `us` setting still covers both US sub-regions for back-compat.
- **Auto Closer — group instance access types**: removed **Friends** and **Private** from the allowed-access-types filter. Group instances only support **Group / Group+ / Public** (Friends & Private are personal-instance only).

### Notes

- Bump version to 1.1.15 across `App.xaml.cs`, `VRCGroupTools.csproj`, `setup.iss`.

---

## [1.1.14] - 2026-10-30

- Added text and CSV import to Bulk inviter with user ID deduplication and profile filters. [Bulk inviter guide](docs/AUTO-INVITE.md#bulk-inviter)
- Added friend counts and account creation dates to user details.

## [1.1.13] - 2026-10-28

- Fixed authentication for creating and updating posts, sending invitations and creating instances. Corrected handling of optional role restrictions.
- Group posts now reports the actual request outcome. Added diagnostics for failed writes.
- Auto closer now resolves access level and region from instance details. Checkboxes replace free-text access and region rules.

## [1.1.12] - 2026-10-28

### Added

- **Auto Closer: allowed access types rule** (`AutoCloserService.cs`, `AutoCloserViewModel.cs`, `AutoCloserView.xaml`)

  New "Allowed Access Types" option in the Auto Closer. Enter a comma-separated list of access levels to allow (e.g. `members,plus` for Group / Group+ only) — any instance with a different access level (e.g. **public**) is automatically closed, with the same logging and Discord webhook notification as the existing rules.

  - Accepts both the app's vocabulary (`members`, `plus`) and VRChat's raw values (`group`, `group_fof`) interchangeably; also supports `friends` and `private`.
  - Leave empty to allow all access levels (rule off) — fully backward compatible.
  - Instances with an unknown/missing access type are never closed by this rule.
  - The instance list now shows a color-coded **Access** badge on every instance (Public = red, Group / Group+ = green) so you can see exactly what the Auto Closer will target at a glance.

---

## [1.1.11] - 2026-10-28

- Corrected an application version mismatch that caused the updater to repeatedly offer the installed release.

## [1.1.10] - 2026-05-11

### Fixed

- **Auto-updater causing 0xc0000142 crash after update** (`UpdateService.cs`)

  The batch script written by the updater used Unix `\n` line endings. Windows `cmd.exe` does not reliably parse Unix line endings, causing the `copy` command to be skipped or malformed — leaving the destination executable empty or corrupted. When that corrupted exe was launched, Windows reported error 0xc0000142 (DLL initialization failed / invalid image).

  Additional hardening applied in the same fix:
  - The batch script is now written with ASCII encoding and Windows CRLF line endings.
  - A 4-second initial delay is added before the first copy attempt, ensuring the old process has fully exited before the file is touched.
  - The `.NET` single-file bundle extraction cache (`%TEMP%\.net\VRCGroupTools\`) is deleted before the new exe is launched, preventing stale/mismatched native DLLs from a previous version causing startup failures.
  - A minimum-size check on the downloaded ZIP validates the file before extraction.

---

## [1.1.9] - 2026-05-11

### Fixed

- **Discord webhooks not sending after saving settings** (`DiscordWebhookService.cs`)

  Three bugs were causing Discord webhook notifications to be silently dropped even when valid webhook URLs were configured in Discord Settings.

  1. **`IsConfiguredForGroup` only checked the legacy field.**  
     `GroupConfiguration.DiscordWebhookUrl` is a legacy migration field. The Discord Settings UI saves webhook URLs to the per-category fields (`DiscordWebhookMemberEvents`, `DiscordWebhookRoleEvents`, etc.). Because `IsConfiguredForGroup` only checked the legacy field, it always returned `false` for groups configured through the current UI, causing `SendModerationActionAsync` to exit silently.  
     *Fix:* Now checks all per-category webhook fields, the legacy field, and the global webhook as a last resort.

  2. **Global webhook fallback was gated on `groupId` being empty.**  
     In `SendMessageAsync`, the fallback to `Settings.DiscordWebhookUrl` was guarded by `&& string.IsNullOrEmpty(groupId)`. Since every group event carries a `groupId`, the global webhook was never reached as a fallback, silently dropping messages when no per-group webhook was set.  
     *Fix:* The global webhook is now tried whenever no group-level webhook resolves, regardless of whether a `groupId` was supplied.

  3. **`GetWebhookUrlForEventType` returned `null` instead of the global webhook.**  
     When neither the per-category nor the legacy per-group webhook was set, the method returned `groupConfig.DiscordWebhookUrl` (null), rather than falling through to the global settings webhook. `SendAuditEventAsync` then logged "Webhook not configured" and returned without sending.  
     *Fix:* The method now chains: category webhook → legacy per-group webhook → global settings webhook.

## Earlier releases

Highlights from the original README are preserved here for reference.

- **1.1.5** added Auto closer, Game log, trusted-user exclusions and separate thresholds for preemptive bans. Audit exports gained instance and world details.
- **1.1.0** introduced Inviter hub, profile previews and age verification filters for invitation and join request workflows.
- **1.0.7** added saved-data controls for group details, posts, bans and badge scans, and addressed duplicate Discord audit messages.
- **1.0.6** introduced security monitoring, configurable thresholds, moderator action history and member backup comparisons with recovery via invitations.
- **1.0.5** included group management, Discord webhooks, role removal, badge scans, events and posts.
