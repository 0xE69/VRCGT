# Release verification

## Version 1.2.10

The [member review tests](../tests/UiTests/MemberReviewTests.cs) open a 10,000-member SQLite backup without contacting VRChat. They check role names, filtering by role ID, duplicate names, offline access, profile details, search and group changes. All six member and backup renders matched the packaged application.

The local run passed 422 checks across ten suites, including 57 updater checks. The interface review produced 176 renders with no binding errors. The [audit tests](../tests/SecurityAuditTests/AuditFetchTests.cs) use simulated responses. To check a live account, select the group, refresh **Dashboard** and **Audit logs**, then review **Activity centre**. If a check fails, [prepare a private report](PRIVATE-REPORTS.md) with diagnostics enabled.

## Version 1.2.9

The [World Explorer tests](../tests/UiTests/DiscoveryTests.cs) use simulated VRChat responses. They cover the theme gallery, filters, saved worlds, recommendations and returning to the instance draft. The local run passed 417 checks across ten suites, including 56 updater checks. The interface review produced 170 renders with no binding errors. The nine World Explorer views matched the packaged build. A live search with a signed-in VRChat account remains unverified.

## Local review of 1.2.8

The release runner unpacks the ZIP into a temporary directory and uses a test-only startup hook to load application resources and draw text. This checks DirectWrite initialization in the shipped WPF package. The test exits before sign-in, update checks or database access. See the [packaged startup check](../tests/InstanceInviteTests/README.md#packaged-wpf-startup-check).

Private reporting checks include synthetic log and configuration filtering, optional sections, preview, confirmation, edit reset, recipient separation, corruption rejection and file overwrite protection. The public tests use temporary key pairs. The separate owner check opens a synthetic file with the matching Windows key. It is excluded from CI. [Private report guide](PRIVATE-REPORTS.md)

## Local review of 1.2.7

The desktop application and all ten test projects now target .NET 11. For a security update, use the [runtime and package checks](UPDATE-RELEASE.md#check-the-bundled-net-version) and run the upgrade fixture from the previous local version as well as the published releases. The fixture uses offline packages and a disposable destination.

## Local review of 1.2.6

The [workspace tests](../tests/UiTests/WorkspaceTests.cs) exercise first start, migration rollback, repeat startup, saved drafts, preserved delivery records, a live SQLite write-ahead log, backup and export, invalid restores, restart selection and a missing drive. History fixtures cover group isolation, incomplete lines, room reuse, repeat visits, opener attribution, filters and the handoff to a new draft. The UI gallery contains 159 renders across 21 workspace routes and related dialogs.

Run `dotnet run --project tests/UiTests -c Release -- installer/Output/ui-review` for offline tests and the gallery. Append `--workspace-only` to skip the render pass during iteration. The local package is separate from public releases.

## Version 1.2.5

The Windows workflow verifies the installer, portable package and ten offline test suites. Pull requests run the checks before publication. The [build results](https://github.com/0xE69/VRCGT/actions/workflows/build.yml) record each run. The [release feed](https://github.com/0xE69/VRCGT/releases) lists downloadable versions.

| Area | What the checks cover |
| --- | --- |
| Dashboard | Hourly readings, prior-day comparison, audit event deduplication, failed request counts, read-only operation and group changes during a refresh. |
| Activity centre | The suite stops an empty SQLite run alongside pending join requests and mocked audit polling. It verifies cancellation, navigation and independent resume. Security tests cover an audit response received after Stop. |
| Membership | SQLite role additions, role removals and row removals survive reopening the database. An interrupted member request reports an incomplete result to callers requiring a complete roster. |
| Group info | The UI suite uses a simulated statistics provider. A second preview reads synthetic history points from a local JSON file and renders the chart, figures and scan date. [Sample chart](images/member-history.png) |
| Interface | The standard gallery contains 154 renders across 20 workspace routes and associated dialogs. The optional sample chart adds a 155th image. [Reproduce the interface review](INTERFACE-REDESIGN.md) |
| Staff & safety | Offline logs and SQLite fixtures cover roles and individual overrides, duplicated events, unfinished visits, conflicting openers, staff coverage, room timelines, CSV safety, avatar ID matches and group isolation. |
| Auto closer | Offline instance and audit responses cover multiple openers, duplicate names, mismatched worlds and groups, denied access, manual closure, group changes and whitelist persistence. |
| Bulk inviter | The WPF test starts an empty SQLite monitor, changes pages, returns to the running tab and checks Stop and group changes. Set `VRCGT_TEST_BACKGROUND_SCAN=1` to wait for a second scan on Group info. |
| Updates | The candidate tests check discovery and staging with installed-version fixtures for 1.1.18, 1.1.34 through 1.1.42 and 1.2.0 through 1.2.4. The original 1.1.18 updater also runs separately against the candidate. |

These checks exercise offline transports, temporary data and disposable updater targets. Live VRChat operations, Discord delivery and replacement of a user's installed copy require separate verification.

## Run the suites

From the repository root on Windows with the .NET 11 SDK and Python 3, run the full source checks or a single project.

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
| [SecurityAuditTests](../tests/SecurityAuditTests) | Unique audit events, separate ban thresholds, automatic removal safeguards, incident restoration and polling recovery |
| [BulkSqliteTests](../tests/BulkSqliteTests) | Read-only scans, shared queue, account sessions, timing and verification methods |
| [UiTests](../tests/UiTests) | WPF rendering, bindings, navigation, command coverage and SQLite roster edits |

## Verify a packaged build

Follow the [build and packaging instructions](UPDATE-RELEASE.md#build-and-verify-locally) in order. The `release-tests` mode builds the test projects without rebuilding the application. It compares each referenced application DLL with the Release assembly and passes the portable ZIP and expected version to the updater suite. The standalone metadata regression uses its own model checks.

To repeat the checks against the same binaries and packages, run `python installer/verify-history-release.py frozen-tests`. The test runner writes logs and result JSON under `installer/Output/<version>-verification/`. Package hashes and binary metadata are in `installer/Output/package-manifest.json`.

On GitHub, open a successful [Build and Release run](https://github.com/0xE69/VRCGT/actions/workflows/build.yml). Its artifacts include the Windows package and the separate `VRCGT-interface-review-v<version>` gallery. The public updater reads GitHub Releases.

## Verification history

Earlier releases added the following checks. The counts refer to the test groups in each recorded build. Coverage and suite sizes have since changed.

| Version | Coverage |
| --- | --- |
| 1.2.4 | Added observed attendance, room lifetimes, avatar watchlist checks and update staging from 1.2.3. |
| 1.2.3 | Added Auto closer exemptions, Bulk inviter navigation checks and update staging from 1.2.2. |
| 1.2.2 | Added member history previews, cached roster edits, incident recovery and update staging from 1.2.1. |
| 1.2.1 | Expanded compact layouts, badge scanner states and update staging from 1.2.0. |
| 1.2.0 | Added navigation, theme, scaling and binding checks alongside audit polling recovery. |
| 1.1.23 | Extended invitation tests to retained encounters, exact identities, changed account and group scope, and shared invitation history. |
| 1.1.22 | Verified both room-join marker formats, incomplete transitions and updater compatibility. The packaged run passed 225 checks across seven suites. |
| 1.1.21 | Added checks for ambiguous log entries, session changes, invitation timing and legacy update staging. The final packaged run passed 199 checks across seven suites. |
| 1.1.20 | Verified publication approvals, scheduling, webhook delivery logic, group metadata and invitations. The offline run passed 91 checks across five suites. |

[README](../README.md) · [Changelog](../CHANGELOG.md)
