# VRCGT interface redesign

## Objective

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
python installer/package-update.py
python installer/verify-history-release.py release-tests
```

Packaging requires a previously published self-contained executable at `src/bin/Publish/VRCGroupTools.exe`. The release workflow builds that executable, compiles the installer, verifies version/checksum consistency, runs all ten offline suites against the packaged assembly and retains the interface gallery as a separate Actions artifact.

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

## Release

Version 1.2.0 synchronizes App.Version, project/package version, assembly/file versions, installer definition and changelog. The update suite explicitly checks the candidate from versions 1.1.18, 1.1.34 through 1.1.42, including archive, sidecar checksum and embedded executable version. Build/test results and package digests are retained under `installer/Output/1.2.0-verification` and in GitHub Actions.

The completed local packaged-build run passed all ten suites: Group Invite 11 checks, Instance Invite 58, Group Metadata 1, Publication 25, Scheduler/Webhook 31, Auto Invite 151, Update 47, Security/Audit 15, Bulk SQLite 30 and Interface 7. The interface pass generated 105 WPF images, including expanded SQLite controls brought into view in the compact workspace. The final release workflow repeats all suites against the executable it packages. Generated builds, logs and disposable test-fixture directories are excluded from Graphify with `.graphifyignore`.
