# Group tools roadmap

## Workspace features in v1.2.8

[Instance history and database backups](INSTANCE-HISTORY-AND-STORAGE.md) are available alongside [private bug reports](PRIVATE-REPORTS.md). Next priorities are a per-group retention control for observed joins, optional scheduled snapshots with a storage limit and a restore preview that compares the dates of invitation and publication records before switching files.

## Published baseline for v1.2.5

The Dashboard and Activity centre are the first two items in this review. The remaining items describe work to plan and test separately. They are not release promises. [Setup and controls](DASHBOARD-AND-ACTIVITY.md) · [Regression suites](RELEASE-VERIFICATION.md)

| Area | Available today | Next work and acceptance checks |
| --- | --- | --- |
| Dashboard | Group totals, instance occupancy, join requests, unresolved incidents, API status, service counts and four interactive charts. | Add a coverage indicator for gaps in the local audit cache. Test a group with missing days and a failed permissions check. |
| Activity centre | Live service state, last activity, next checks, a short session history, page shortcuts, individual controls and confirmed stop. | Add an optional persistent record of failures and an opt-in notification when a service stops. Check redaction and account isolation before saving any details. |
| Live instances | [Auto closer](AUTO-CLOSER.md) lists active instances, population, access, age gates and verified openers where available. | Build a read-only instance overview with thumbnails, capacity, uptime, compliance, join and copy-link actions. Validate the group, world and current instance before offering any change. |
| Auto closer | Per-group individual exemptions and age, region and access rules. | Add a preview showing each decision, then role, world and time-limited exemptions, schedules, grace periods, closure history and a cancelable countdown. Test conflicting rules, missing openers, role changes and reopened rooms. |
| Security | Action-specific thresholds, trusted users, distinct audit events, alert-only and explicitly enabled enforcement, incident details and reviewed role recovery. | Start with clickable evidence and a read-only historical simulator. Add per-role policies, approval queues and complete pre-action role snapshots. Replaying a log must never change permissions or send a webhook. |
| Analytics | Local hourly membership and online readings, yesterday's member change, seven and 30-day charts, and [staff reports](STAFF-AND-SAFETY.md) with CSV export. | Add comparisons across periods, milestones, retention, busiest hours, world popularity, historical occupancy and CSV/PDF summaries. Show missing coverage and test daylight-saving changes before introducing annual totals. |
| Member profiles | Basic profile views, roster roles and separate audit, invitation and instance records. | Join these records by stable user ID and group. Add staff notes with access controls, retention and deletion. Test alias changes and prevent cross-group disclosure. |
| Inviter hub | Shared invitation history, current run results, account sign-in, SQLite monitoring and stop controls. | Add durable per-run outcomes, queue filtering, account status and an explicit recovery review for interrupted work. Keep results distinguishable from pending work and respect service cooldowns. |
| Discord | Category routing, delivery checks, approval previews for instance announcements and local draft scheduling. | Add test delivery per category, an embed editor, delivery history, reviewed retries, opt-in reporting and milestone summaries. Test uncertain delivery and duplicate prevention with simulated endpoints. |
| Reliability | Windows startup settings, SQLite persistence, local logs, update checksums and recovery from replacement failures. | Verify tray behaviour first. Then add database backups and integrity checks, a searchable log viewer, redacted diagnostics, crash recovery, storage management, release notes and a post-launch health check for upgrades. |

### Operating limits

- Keep VRCGT open or minimize the window to keep background services active. **Close exits VRCGT** even when the tray preference is saved. Do not rely on that preference to continue monitoring.
- Activity history stays in memory for the selected group. Manual backups and restores have no schedule. A stop cannot recall an action already accepted by another service.
- The charts show readings and cached events available to this computer. Staff attendance requires local observations. Avatar watchlist matches alone cannot diagnose a crash.
- The release workflow tests packages against offline services and temporary data. Live approvals, enforcement, invitations and message delivery are outside those tests.

[Return to the README](../README.md)
