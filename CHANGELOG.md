# Changelog

The entries describe changes by version. Check [GitHub Releases](https://github.com/0xE69/VRCGT/releases) for published downloads and [the update guide](docs/UPDATE-RELEASE.md) for automatic updates.

## [1.2.2] - 2026-12-12

- Added **Member history** below **Group details** in **Group info**. The graph uses public VRC Search observations. The card shows members, online members, public posts, average daily growth over 90 days and the source scan date. **Refresh statistics** requests newer figures independently of the profile. Saved figures are reused for 12 hours. [Graph and refresh controls](MANAGED-GROUP-REFRESH.md)
- **Members** reuses the selected group's SQLite roster. Successful role edits, kicks and bans in this view update the saved copy. An interrupted refresh preserves the previous complete roster.
- **Discord → Webhook setup** labels each category URL and explains how to obtain it. **Audit logs** adds distinct colours and marks for joins, leaves and moderation actions. [Setup and examples](docs/DISCORD-AND-AUDIT.md)
- Updated the credit to **Pɪxᴇʟ** and added **Support** links to the sign-in window, workspace footer and Settings. [Discord support](http://discord.gg/conclavevr)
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

### Fixed — GROUP invitations from Game History

- Manual Game History and explicitly enabled Auto GROUP invitations support current and previously encountered users after room changes, instance closure and VRChat client exit. Group eligibility does not depend on current instance/session/world ownership, `JoinNotObserved`, API presence or visible location. Friend-to-instance live-destination/account-authentication guards and publication/privacy approvals remain unchanged.
- Strict recipient identity validation requires the actual matching API response `id`, even with every optional profile filter off. Missing/malformed/mismatched IDs and HTTP/network errors never authorise a send, and failures are cached per account/authentication/group scope rather than retried every five seconds. The final post-pacing guard requires that strict evidence; broad legacy profile consumers keep their existing contract.
- New bounded incremental read-only discovery consumes known-format Joined records from the default local VRChat logs without a completed join, live client or current instance. Left/disconnect/room ending do not remove encountered IDs. Explicit future-local-history consent never includes arbitrary raw imports; unsupported headers remain unsupported and are reported.
- Retain up to 1,000 encounter records in the existing local database, with source warnings: logs and user-controlled history are untrusted discovery, not verified live presence or proof of encounter. Loading/refreshing/select-all never starts automatic sending.
- Enabling Auto confirms exact selected group, acting account, visible current/past history IDs/count/filters and whether future exact-ID local tracking records are included. Raw-log imports/contacts do not silently expand scope. Checks run every five seconds without overlapping sends; sending remains paced at least thirteen seconds apart. Off, logout, account/auth/group/filter/history-scope changes and view/app close revoke consent. Always disabled after restart.
- Shared durable exact-group/recipient ledger suppresses duplicates across entrypoints before HTTP, including Sent/InFlight/Unknown; Failed requires deliberate manual retry, never automatic retry. Membership uses known cached evidence or bounded, paced exact membership reads; only successful `200 null` proves nonmembership when unknown. API errors/unknown and blocked/invalid/self/unresolved identities are skipped, not assumed eligible. No blanket complete-cache activation requirement.
- Manual Game History confirmation pins account/authentication and group before confirmation and rechecks after pacing at dispatch. Exact valid UUIDs/unique API identities replace display-name guessing.

### Verification and limits

- Offline tests use temporary databases, fake transports and plain WPF Application; no production startup, real login, invitations or user database access. Candidate ZIP/installer are local review artifacts until parent review/publication.
- The published 1.1.22 log-header issue remains unconfirmed pending v2 diagnostic user data; this release does not change or claim to fix parser header formats. Existing source/marker diagnostics remain informational for group invitations.
- See `docs/releases/1.1.23-HISTORY-GROUP-INVITES.md` for scope and evidence.

---

## [1.1.22] - 2026-11-08

### Fixed

- Current-instance detection accepts the reported `Entering Room:` → `Joining` → name-only `Joining or Creating Room:` → `Successfully joined room` sequence. The second stage preserves the valid pending address; completion requires that address in the current transition. Legacy `OnJoinedRoom` remains supported.
- New room entries, new joins, leave/disconnect, process/log replacement and truncation invalidate earlier state. Latest incomplete or malformed transitions never fall back to a historical destination. Event prefixes are matched at the Behaviour payload start, not as substrings inside world names; logs remain untrusted hints, never authenticated API presence.
- Separately fixes first-refresh baseline loss beyond the old five-megabyte tail using a bounded 64 MB initial scan and incremental appends. Scan-limit, freshness and session failures display privacy-safe diagnostic codes rather than declaring the user offline. Automatic API corroboration, pacing, opt-in and final-send guards are unchanged.

### Verification and limits

- The sanitized report established a fresh 1,930,060-byte log, six successful-join markers and zero `OnJoinedRoom` markers. This is a confirmed marker-compatibility defect, not a quiet-log or five-megabyte-tail diagnosis. Report-derived fixtures use only marker order/metadata and synthetic redacted payloads, not a captured private log.
- Offline RED→GREEN proof covers both shipped 1.1.21 source and the candidate. Real client acceptance still requires the user to test the update. See `docs/releases/1.1.22-LOG-MARKERS.md` and `docs/RELEASE-VERIFICATION.md`.

---

## [1.1.21] - 2026-11-07

### Fixed

- Automatic occupant discovery treats every log record (including apparently genuine timestamps/envelopes) only as an untrusted hint. Before automatic eligibility, a paced read-only API lookup must return the exact recipient identity, `state=online` and exact current location. Missing/hidden/private/offline/non-friend/mismatched/expired presence never authorizes an invitation; not all occupants are supported.
- Presence lookup pacing is enforced at actual outbound HTTP initiation with a per-service asynchronous gate and monotonic clock, so shared API waits and concurrent callers cannot compress the thirteen-second minimum. Cancellation and context revocation stop queued reads; response waits do not hold the dispatch gate.
- Friend-to-current-instance batches now pin the acting account and authentication generation before confirmation, rechecking for each recipient and after API pacing immediately before HTTP. Same-account reauthentication also revokes the old batch.

- Instance Inviter now has an actual, explicitly opted-in Auto Invite checkbox: confirm the exact group/account/current instance and filters once, then detect locally every five seconds. Group invitations only, paced at least thirteen seconds apart; no automatic load/restart/resume, instance invitations or posting.
- Incremental process/session-pinned logs track discovery hints and departures without display-name guessing. Membership/history/filter checks precede one new-candidate presence lookup, paced at least thirteen seconds apart; positive evidence expires after twenty seconds including pacing/network time and is revalidated immediately before dispatch. Unchanged candidates (including failed/hidden/expired evidence) are never automatically re-fetched within the confirmed session. Metadata needed by enabled filters remains separately cached; manual review flows are unchanged.
- All manual/automatic group invitations share atomic durable duplicate suppression. Sent/Unknown/InFlight stay blocked across restarts; automatic claims also block known Failed outcomes. Rejections and uncertain writes stop Auto Invite, never retry every five seconds. Off, logout/context/rejoin/filter/view/shutdown changes revoke dispatch after pacing and immediately before HTTP. Rate-limit Retry-After is respected centrally.
- Updater now selects the newest usable stable release from **0xE69/VRCGT**, resets stale download state, requires the exact portable ZIP/root executable, bounds downloads/extraction, checks supplied SHA256s and uses a bounded Unicode-safe atomic replacement helper with backup, rollback on launch failure and persistent error logs.
- A legacy-compatible portable ZIP is built alongside the installer. Version 1.1.18's actual updater source is exercised in an isolated fixture through discovery, download, staging, copy and dummy-executable relaunch; production App/installed executable is never started or replaced by tests.

### Verification and limits

- Offline AutoInviteTests and UpdateTests join every previous regression suite; compiled WPF/DI checks use a plain Application. Live VRChat invitation and installed GUI acceptance remain separate.
- See `docs/AUTO-INVITE.md`, `docs/UPDATE-RELEASE.md` and `docs/RELEASE-VERIFICATION.md`. Public release upload/readback is a separate explicitly approved parent-agent operation, not implied by local packaging.

---

## [1.1.20] - 2026-11-07

### Added

- Persistent shared group-invite ledger and cache-aware member/history filters, exact UUID moderation lookup, and explicit Game Log ban confirmation.
- Calendar rule editor, timezone-aware recurrence and ready news drafts. Local checks start explicitly and restart paused.
- Integrated one-item approval windows for calendar creation and scheduled/manual news. Preview includes exact account/group/action, full payload, audience, notifications, UTC dates and actual PNG. Local saving never uploads or publishes.
- Separate durable artwork/publication effects. Account/session/group changes, permission loss, edits and expiry stop dispatch. Partial-success handles are retained; uncertain effects cannot be retried by reopening the same draft.
- Spec-based upload and exact-target readback, with independent news/calendar permission checks. Existing Group Posts create/update uses the same explicit approval boundary.
- Disabled-by-default per-group public-instance Discord announcements with masked DPAPI configuration, privacy checks, durable dedup, backoff and message readback.

### Verification and limits

- Fake-transport publisher, scheduler/webhook, invitation/moderation/instance/metadata regressions and compiled WPF bindings under a plain Application (not production startup).
- Self-contained win-x64 artifact and local installer. No installed app/Desktop replacement, commit, push or public release.
- VRChat contracts are from the explicitly unofficial community specification. Secure setup and separately approved live actions/readback remain acceptance gates; notification delivery is not observable.
- See `docs/SCHEDULER-WEBHOOK-AUDIT.md` and `docs/PUBLICATION-SETUP.md` for setup and uncertainty limitations.

---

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

### Fixed

- **Auto Closer — `NotSupportedException` crash when refreshing the instance list from the background loop** (`AutoCloserViewModel.cs`)

  After closing an instance, the auto-closer's `InstanceClosed` handler calls `RefreshInstancesAsync()`, which runs on a **background thread** (not the WPF Dispatcher). That method mutated the `ActiveInstances` `ObservableCollection` and UI-bound properties (`IsLoadingInstances`, `StatusMessage`) directly off-thread, so WPF threw `NotSupportedException: This type of CollectionView does not support changes to its SourceCollection from a thread different from the Dispatcher thread` on every refresh — the instance list would fail to update after each close.

  *Fix:* all `ActiveInstances` / UI-property mutations are now marshalled to the WPF Dispatcher via a small `OnUi(...)` helper (same pattern as `FriendInviterViewModel`), so the list refreshes correctly whether the call originates from the UI button or the background monitoring loop.

- **Auto Closer — repeated `403 "You're not allowed to close an already closed instance"`** (`AutoCloserService.cs`)

  VRChat keeps a **soft-closed** instance in the group-instances list for a while after it's closed, and returns `403` on any re-close attempt. Because the refresh above was failing, the stale instance kept getting re-detected and re-closed every 15s poll, spamming `403` errors in the log.

  *Fix:* added a per-instance **close cooldown** (10 min). Once an instance is closed successfully it's recorded in a `ConcurrentDictionary` and skipped by the monitoring loop until it expires (stale entries are pruned automatically). This stops the re-close hammering for instances we just closed; a genuinely new instance (different ID) is still closed normally.

### Notes

- Bump version to 1.1.17 across `App.xaml.cs`, `VRCGroupTools.csproj`, `setup.iss`.
- Log lines showing `RE?LITY ␦` are a **console rendering artifact**, not a data bug: the group name contains emoji/special characters the log console font can't draw (the API data is correct UTF-8 — `ReadAsStringAsync` reads UTF-8, and the curly apostrophe U+2019 renders fine in the same log). The in-app UI displays the real name correctly.

---

## [1.1.16] - 2026-10-30

### Fixed

- **Auto Closer — group instances never actually closed (404 on the delete call)** (`VRChatApiService.cs`, `AutoCloserService.cs`, `AutoCloserViewModel.cs`, `AutoCloserView.xaml`)

  The close/delete HTTP call hit a VRChat route that doesn't exist: `DELETE /groups/{groupId}/instances/{instanceId}` returned `404 — The endpoint you're looking for is not implemented by our system`, so no group instance was ever actually closed (the parse + region/access/age-gate decision all worked; only the final delete failed). VRChat's real endpoint for closing a group instance is `DELETE /instances/{worldId}:{instanceId}` (worldId and instanceId joined by a colon).

  *Fix:* the API method is now `CloseGroupInstanceAsync(worldId, instanceId)` and hits `instances/{worldId}:{instanceId}`. The `worldId` (already parsed from the instance `location` prefix, e.g. `wrld_f5f8b3dc-...`) is threaded from `GroupInstanceInfo.WorldId` through `AutoCloserService.CloseInstanceAsync` into the API call. The manual "Close" button now passes the whole instance row (not just the instance ID) so the `worldId` reaches the command.

### Notes

- Bump version to 1.1.16 across `App.xaml.cs`, `VRCGroupTools.csproj`, `setup.iss`.

---

## [1.1.15] - 2026-10-30

### Fixed

- **Auto Closer — group instance regions**: split the single "US" checkbox into **US West** and **US East** (VRChat reports `us_west` / `us_east`, not a single `us`). The old exact-match check never matched, so US group instances were being wrongly auto-closed. Region matching is now normalized (`us_west` / `us-west` / `US West` all compare the same), and a legacy `us` setting still covers both US sub-regions for back-compat.
- **Auto Closer — group instance access types**: removed **Friends** and **Private** from the allowed-access-types filter. Group instances only support **Group / Group+ / Public** (Friends & Private are personal-instance only).

### Notes

- Bump version to 1.1.15 across `App.xaml.cs`, `VRCGroupTools.csproj`, `setup.iss`.

---

## [1.1.14] - 2026-10-30

### Added

- **Bulk text-file Inviter** (new `Bulk Inviter` tab in the Inviter Hub)

  Import a list of VRChat user IDs from a text/CSV file on disk (or paste), dedupe against the built-in SQLite `InvitedUsers` DB (skip-already-invited on by default), apply the app's new/user/known/18+ and trust-level filters, and send group invites in one run. See `BULK_INVITER.md`.
  - `📂 Load File` button opens a file dialog (`.txt` / `.csv`) and loads the IDs into the same pipeline as paste.
  - `VRChatApiService`: added `FriendCount` + `CreatedUtc` to user details for richer per-user info.

### Notes

- Bump version to 1.1.14 across `App.xaml.cs`, `VRCGroupTools.csproj`, `setup.iss`.

---

## [1.1.13] - 2026-10-28

### Fixed

- **Group Posts / write requests sent without the API key** (`VRChatApiService.cs`)

  `CreateGroupPostAsync`, `UpdateGroupPostAsync`, `SendGroupInviteAsync` and `CreateInstanceAsync` all POSTed/PUT to the VRChat API **without** the `?apiKey=*** query parameter. The working read methods (`GetGroupPostsAsync`, `DeleteGroupPostAsync`, `CreateGroupEventAsync`) append it, but these four write methods did not — so the request went out unauthenticated and VRChat rejected it. This is why "make a post" silently failed.

  *Fix:* each write method now appends `?apiKey=*** to its request URL, matching the working methods. `CreateGroupPostAsync` no longer sends a `null` `roleIds` array when none are supplied (mirroring the existing `CreateInstanceAsync` guard).

- **Group Posts UI reported success on failure** (`GroupPostsViewModel.cs`)

  `CreatePostAsync` fired the create request without awaiting/inspecting the result, so the status bar always showed "Post created!" even when the API returned `null` (rejected). It now awaits the result and shows a clear "Post failed - see log" message when the API returns nothing.

- **Post / invite / create-instance requests now logged to the file** (`VRChatApiService.cs`)

  The post, invite and create-instance write methods now call `LogHttp` so the raw request URL and API response body are written to `%LOCALAPPDATA%\VRCGroupTools\Logs` — the same path the working methods already used. Makes it easy to diagnose any future write failure.

- **Auto Closer: public (and other) instances never closed — access type parsed as "unknown"** (`VRChatApiService.cs`)

  The group-instances endpoint does **not** surface the group access type as a top-level field — it only carries it inside the `location` string (e.g. `wrld_x:123~group(grp_y)~groupAccessType(public)~region(us)`). The old parser only read `item["groupAccessType"]` / `item["accessType"]`, so every group instance fell through to `null` → displayed as **"unknown"** → the Auto Closer's safe default (keep unknown) meant a **public** instance was never closed even when only Group / Group+ was allowed.

  *Fix:* new `ExtractAccessType` helper checks the top-level `groupAccessType`/`accessType` field, then regex-parses `groupAccessType(...)` out of the `location` string, then falls back to the `type` field. A parsed value is now logged per instance (`GROUP-INSTANCES`) for easy verification.

- **Auto Closer: region always "unknown" — region now parsed from the location string** (`VRChatApiService.cs`)

  Same root cause as above: `region` is only present inside the `location` string (`~region(us|eu|jp)`), not as a top-level field, so `instance.Region` was always `"unknown"`. Previously harmless (region left empty = allow all), but it would have broken the new region checkboxes. New `ExtractRegion` helper checks the top-level `region` field, then regex-parses `region(...)` from `location`, then defaults to `"unknown"`.

- **Auto Closer: Allowed Regions + Allowed Access Types are now checkboxes** (`AutoCloserView.xaml`, `AutoCloserViewModel.cs`)

  Replaced the two comma-separated text boxes with clear checkbox groups — **Access Types** (Group / Group+ / Public / Friends / Private) and **Regions** (US / EU / JP). Checked boxes are the allowed set; anything else is closed. Leaving all unchecked = allow all. The ViewModel bridges between the checkboxes and the existing comma-separated settings, so saved settings stay backward-compatible (no `SettingsService` changes).

---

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

### Fixed

- **In-app version string drift causing perpetual update loop** (`App.xaml.cs`)

  The v1.1.10 release shipped with the hardcoded `App.Version` string still set to "1.1.8" — the version bump existed only as an uncommitted working-tree change. The auto-updater compares the in-app string against the latest release tag, so every v1.1.10 install reported itself as v1.1.8 and perpetually saw an "available update" to v1.1.10, i.e. itself.

  *Fix:* `App.Version` now matches the actual release (1.1.11), and all version locations (`App.Version`, csproj `Version` / `AssemblyVersion` / `FileVersion`) are committed together so the string can never silently drift again.

---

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
