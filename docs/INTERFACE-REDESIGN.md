# VRCGT interface redesign

## Version 1.2.2 design review · 12 December 2026

**Group info** places **Member history** below the profile and details. The card shows members, online members, public posts and 90-day average daily growth above a line chart. The dates under the line show the actual range of samples. The source link, scan date, status and **Refresh statistics** belong to the card. The page header refreshes the VRChat profile. [Group data guide](../MANAGED-GROUP-REFRESH.md)

**Members** opens the local roster first. **Discord → Webhook setup** labels the URL fields and lists missing destinations. **Audit logs** pairs each event description with a stripe and marker, including green plus signs for joins and amber minus signs for leaves. Sign-in, the workspace footer and Settings link to support. [Discord and audit screenshots](DISCORD-AND-AUDIT.md)

### Render the current screens

From the repository root on Windows, run the standard WPF render suite. It uses sample data for the full workspace.

```powershell
dotnet run --project tests/UiTests -c Release
```

Open `installer/Output/ui-review/index.html`. The standard gallery includes 127 images. Check the compact and light variants of `GroupInfoView`, `MembersListView`, `DiscordSettingsView` and `AuditLogView`. Compare the full-size images at 144 DPI to the thumbnails. The same test project checks that saved role and membership edits survive reopening SQLite.

For a separate review of the chart with public data, supply an output directory and a local JSON response from the [VRC Search group endpoint](https://search.vrcwwt.com/developers/). The file must contain a group object with non-empty `member_history.points`. In the following example the saved response is `installer/Output/group-stats.json`.

```powershell
dotnet run --project tests/UiTests -c Release -- installer/Output/ui-review installer/Output/group-stats.json
```

The extra image, `Public-member-history.png`, uses the native card at its measured height. In the 1.2.2 review this exposed low contrast when the card was detached from the page. The preview now inherits the workspace foreground and shows the complete scan date. The local run rendered 128 images with zero construction or rendering failures. [Rendered member history](images/member-history.png) · [Build verification](RELEASE-VERIFICATION.md)

## Version 1.2.1 design review · 12 December 2026

This patch builds on the 1.2.0 release. The Windows release workflow verifies the installer and portable archive and tests update staging from 1.2.0 before publication.

### Review materials

- Open `installer/Output/targets/index.html` for the 33 first-pass concepts. These illustrate layout, hierarchy and density. The working screens retain the app’s actual capabilities, including the read-only group overview.
- Open `installer/Output/ui-review/index.html` for 127 WPF renders. Each thumbnail links to a 144 DPI image. The gallery includes all 17 workspace destinations in wide and compact windows, all five invitation modes, light and dark themes, dialog states, an expanded SQLite source, the post editor and ban search.
- Compare `installer/Output/BadgeScanner-before.png` with `installer/Output/ui-review/BadgeScannerView-compact.png`. At 850 × 660 the results area now fits eight complete rows. The earlier view showed one. The scanner uses a 34-unit row, one strip for totals, an always-visible Group ID label, progress during scans and a footer for selection actions. The overflow menu contains the two actions for all unverified members.
- Rerun `dotnet run --project tests/UiTests -c Release` from the repository root to regenerate the application gallery. Output is local and excluded from source control. The initial concepts remain separate.

### What changed after inspection

Three reviewers checked community management, operations and settings, and invitations. Corrections included contrast on dark surfaces, active group truncation, missing avatar fallbacks, compact switches, popup and editor spacing, and overly tall log rows. The app frame uses icons in place of sequence numbers. Long forms scroll as needed. A persistent caption keeps input labels clear of entered values.

Scanner rows now append individually as results arrive. The selection count includes selections across filters and resets on cache reload. Kicked members appear in All and have their own total. Unknown results remain separate from unverified members. Test fixtures exercise 9,805 synthetic results, filter changes, selection, cache restoration and running controls.

### Verification scope

The local Release build and all ten offline suites passed across the review runs. The final UI run generated 127 full-size images with no reported render, navigation or binding failures. The gallery references 127 thumbnails and 127 full-size images, all present. The in-app browser blocked local file navigation, so interactive gallery filtering remains unverified.

The updater suite passed 36 checks outside the restricted sandbox after two dummy replacement tests timed out in it. No candidate archive or installer was produced for this iteration. The NuGet vulnerability feed was unavailable during the build. There was no live login, moderation, publishing, invitation or update of the installed application.

Graphify refreshed the local code graph with 5,012 nodes in 262 communities. Its HTML overview aggregates communities at this size. The local VRCGT global index entry was refreshed as well.

## Version 1.2.0 redesign objectives

Redesign the complete Windows application as a coherent, readable group-management workspace. Preserve existing commands, authentication, shared invite history, moderation confirmations and publication approvals. The requested budget is a quality benchmark; no paid services or purchases are required.

## Design direction

- A calm slate workspace, clearly separated surfaces, restrained violet brand accent, and semantic success/warning/error colors.
- Grouped navigation with an unmistakable selected state, compact account/group controls, and reachable settings.
- Consistent page titles, contextual descriptions, action hierarchy, field labels, table spacing and empty states.
- Vector-native WPF controls for sharp high-DPI rendering. Keyboard focus, scrolling, text contrast, light mode and smaller windows are acceptance criteria.
- Keep task actions near their inputs. Keep destructive actions visually distinct and retain existing confirmations.

## Plan and acceptance gates

1. Inventory every view, command, named control and event handler before changing layouts.
2. Build shared design resources and redesign the application shell.
3. Rework community screens: Group Info, Posts, Join Requests, Members, Bans, User Search and Backup.
4. Rework Inviter Hub and its five modes, including accounts, SQLite monitoring and independent timing.
5. Rework instance creation, calendar, audit, Discord, security, automation, settings and all dialogs.
6. Render populated and empty screens at normal and compact sizes; inspect every screen and correct layout problems.
7. Validate bindings, command reachability, keyboard behavior, theme/scaling and existing offline feature regressions.
8. Review the application as a whole, resolve remaining inconsistencies, generate final renders and document observed limitations.
9. Build/version/package the final release, verify updater compatibility, refresh the local Graphify index and register it in the local global graph.

## Screen coverage

Shell; Group Info; Group Posts; Join Requests; Inviter Hub; Group Inviter; Game History Inviter; Friend Manager; Game Log; Bulk Inviter; Badge Scanner; User Search; User Profile; Members; Bans; Member Backup; Audit Logs; Calendar Events; Instance Creator; Discord; Open Instance Announcements; Security; Auto Closer; Kill Switch; App Settings; Login; Additional Account Login/2FA; Update Prompt; Publication Approval; History Invite Confirmation; Moderation.

## Included audit reliability repair

An unsuccessful audit HTTP request previously became an empty list in two layers, producing a false successful status. The repair propagates an explicit failure, retains cached pages, preserves the initial error status, reports session/permission/timeout/transport failures, observes Retry-After, and allows subsequent scheduled polling to recover. History failures retain completed pages and release progress subscriptions. Fifteen offline security/audit checks passed before UI work began.

## Validation boundaries

Offline test doubles and synthetic data are used for rendering and behavioral checks. Live invitations, moderation, messages, publications, account sign-ins and real user databases are not used as test fixtures. Reports must distinguish tested behavior from actions that require a live VRChat session.

## Completed design review

All 30 XAML screens and the two code-built windows use shared workspace resources. The review covers 23 section controls at wide/compact sizes and in light mode, both shell themes, a 1100 x 740 shell at 125% zoom, all 17 navigation routes, all five Inviter Hub modes, and nine dialog states. Images are rendered by WPF at 144 DPI, not mockups. The smallest zoomed workspace scrolls horizontally and vertically when necessary to keep actions reachable.

| Area | Reviewed changes |
| --- | --- |
| Shell / overview | Grouped navigation, selected state, group management, account identity, large community summary and four statistics |
| Posts / join requests | Clear card hierarchy, aligned actions, readable verified badges, selection-dependent batch controls |
| Members / search / bans / backup | Consistent tables, filters, profile panels and restore controls; corrected backup status/detail visibility and busy state |
| Inviter Hub | Five compact mode selectors, shared-history context, SQLite/source controls and sending-account grid retained |
| Game history / activity / friends | Search, filtering, retained history, visible batch actions and virtualized lists retained |
| Calendar / instance creation | Main creation task first, optional scheduling collapsed, numbered world/settings steps, publication approvals retained |
| Audit | Readable filters, wrapping error status, cached-log retention and explicit failed-fetch states |
| Settings / Discord / security / automation | Grouped settings, persistent Save actions, working palette choices and corrected Auto Closer loading visibility |
| Login / additional accounts | Consistent fields, supported 2FA method selection and clear email/recovery instructions |
| Update / profile / moderation / approvals | Shared surfaces and typography, unclipped update summary, original confirmations and exact publication preview retained |

Review-driven corrections included corrupted title-bar glyphs, compact toolbar wrapping, update-dialog clipping, horizontal scrollbar page commands, absent-image handling, settings hyperlinks, and invalid visibility/enabled converters. Preview-only inherited DataContext/foreground and dispatcher-shutdown issues were also corrected so test renders represent the actual windows.

## Reproducing validation

From the repository root on Windows with .NET 8:

```powershell
dotnet run --project tests/UiTests -c Release
```

For the packaged suites, follow the [Windows build and verification steps](UPDATE-RELEASE.md#build-and-verify-locally). The release workflow builds the self-contained executable, compiles the installer, verifies version/checksum consistency, runs all ten offline suites against the packaged assembly and retains the interface gallery as a separate Actions artifact.

Local visual evidence: `installer/Output/ui-review/index.html` and `review.json`. The UI suite fails on lost command/event/control contracts, invalid binding paths/conversions, failed navigation or rendering, and incorrect join-request/backup/loading states. A null selection in a hidden detail panel is allowed only after verifying the null intermediate property; missing properties still fail.

Functional suites cover group/instance invitations, group metadata, publication approval and journals, scheduler/webhook flows, auto-invite behavior, updater compatibility, security/audit recovery, SQLite shared history, multi-account timing and email/recovery verification. Live VRChat/Discord delivery, real account authentication, tray/OS startup registration and destructive moderation are outside the offline test boundary. This is not a claim that every possible live service response has been exercised.

## Local Graphify record

Code-only extraction and deterministic clustering run locally, without model calls or cloud upload:

```powershell
# From source/
graphify extract . --code-only --max-workers 2 --no-cluster --out ..
# From the parent Vrcgt/ directory
graphify cluster-only . --no-label
graphify global add ./graphify-out/graph.json --as VRCGT
```

Outputs live in the parent `graphify-out` directory: `graph.json`, `graph.html` and `GRAPH_REPORT.md`. The VRCGT entry is registered in the existing local global graph; other projects are retained. Code-only indexing skips prose/image content, and some top-level C# programs expose no symbols to the extractor. Relationships marked inferred are navigation hints, not proof of runtime behavior. This document records the design and test decisions separately from the code graph.

## Previous release · 1.2.0

Version 1.2.0 synchronizes App.Version, project/package version, assembly/file versions, installer definition and changelog. The update suite explicitly checks the candidate from versions 1.1.18, 1.1.34 through 1.1.42, including archive, sidecar checksum and embedded executable version. Build/test results and package digests are retained under `installer/Output/1.2.0-verification` and in GitHub Actions.

The completed local packaged-build run passed all ten suites: Group Invite 11 checks, Instance Invite 58, Group Metadata 1, Publication 25, Scheduler/Webhook 31, Auto Invite 151, Update 47, Security/Audit 15, Bulk SQLite 30 and Interface 7. The interface pass generated 105 WPF images, including expanded SQLite controls brought into view in the compact workspace. The final release workflow repeats all suites against the executable it packages. Generated builds, logs and disposable test-fixture directories are excluded from Graphify with `.graphifyignore`.
