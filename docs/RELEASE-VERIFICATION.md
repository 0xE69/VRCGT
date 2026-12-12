# Release verification

## Version 1.2.2

The first Windows build for [pull request #38](https://github.com/0xE69/VRCGT/pull/38) passed packaging and all ten offline suites on 12 December 2026. The release job was skipped for the pull request. Check the release feed for availability. [Build results](https://github.com/0xE69/VRCGT/actions/runs/48999499673) · [Published releases](https://github.com/0xE69/VRCGT/releases)

| Area | What the checks cover |
| --- | --- |
| Membership | SQLite role additions, role removals and row removals survive reopening the database. An interrupted member request reports an incomplete result to callers requiring a complete roster. |
| Group info | The UI suite uses a simulated statistics provider. A separate local render loaded a public VRC Search response with 29 history samples and displayed the scan date and four figures. [Public example](images/member-history.png) |
| Interface | The standard gallery contains 127 renders. The optional public snapshot produces a 128th image. The local snapshot run completed with zero construction or rendering failures. [Reproduce the interface review](INTERFACE-REDESIGN.md) |
| Updates | The candidate tests check discovery and staging with installed-version fixtures for 1.1.18, 1.1.34 through 1.1.42, 1.2.0 and 1.2.1. The original 1.1.18 updater also runs separately against the candidate. |

These checks exercise offline transports, temporary data and disposable updater targets. Live VRChat operations, Discord delivery and replacement of a user's installed copy require separate verification.

## Run the suites

From the repository root on Windows with the .NET 8 SDK and Python 3, run the full source checks or a single project.

```powershell
python installer/verify-history-release.py build-tests
```

```powershell
dotnet run --project tests/UiTests -c Release
```

| Project under `tests/` | Coverage |
| --- | --- |
| [GroupInviteTests](../tests/GroupInviteTests/README.md) | Shared history, exact identities, moderation decisions and incomplete membership reads |
| [InstanceInviteTests](../tests/InstanceInviteTests/README.md) | Current-instance destination checks and friend invitations |
| [GroupMetadataRegression](../tests/GroupMetadataRegression) | Group renames, icon updates and preserved settings |
| [PublicationTests](../tests/PublicationTests) | Approval, image uploads, persistence and readback |
| [SchedulerWebhookTests](../tests/SchedulerWebhookTests) | Local scheduling, destinations, review and cancellation |
| [AutoInviteTests](../tests/AutoInviteTests) | Encounter history, scope changes and invitation controls |
| [UpdateTests](../tests/UpdateTests) | Catalog selection, checksums, download interruptions, staging, replacement and rollback |
| [SecurityAuditTests](../tests/SecurityAuditTests) | Unique audit events, monitoring windows and polling recovery |
| [BulkSqliteTests](../tests/BulkSqliteTests) | Read-only scans, shared queue, account sessions, timing and verification methods |
| [UiTests](../tests/UiTests) | WPF rendering, bindings, navigation, command coverage and SQLite roster edits |

## Verify a packaged build

Follow the [build and packaging instructions](UPDATE-RELEASE.md#build-and-verify-locally) in order. The `release-tests` mode builds the test projects without rebuilding the application. It compares each referenced application DLL with the Release assembly and passes the portable ZIP and expected version to the updater suite. The standalone metadata regression uses its own model checks.

To repeat the checks against the same binaries and packages, run `python installer/verify-history-release.py frozen-tests`. The test runner writes logs and result JSON under `installer/Output/<version>-verification/`. Package hashes and binary metadata are in `installer/Output/package-manifest.json`.

On GitHub, open a successful [Build and Release run](https://github.com/0xE69/VRCGT/actions/workflows/build.yml). Its artifacts include the Windows package and the separate `VRCGT-interface-review-v<version>` gallery. The public updater reads GitHub Releases.

## Earlier reports

- [1.2.1 and 1.2.0 interface reviews](INTERFACE-REDESIGN.md)
- [1.1.23 history invitations](releases/1.1.23-HISTORY-GROUP-INVITES.md)
- [1.1.22 and 1.1.21 frozen package evidence](releases/1.1.22-VERIFICATION.md)
- [1.1.20 verification](releases/1.1.20-VERIFICATION.md)

[README](../README.md) · [Changelog](../CHANGELOG.md)
