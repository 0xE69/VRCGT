# Group operations

**Local 1.3.0 preview**  ·  [Return to the project](../README.md)

Open **Operations** in the title bar. Work in the main window alongside it. A group change closes Operations. Use **Ctrl+K** for page search, loaded member search and the compact layout switch. The menu icon collapses the sidebar. Drag a resizable table header edge to save its column width locally.

## Design and implementation plan

| Area | First workflow | What remains |
| --- | --- | --- |
| Member history | Open a member from Members, look up a user ID, see local events and add staff notes | Profile links across every page, full historical role reconstruction |
| Security | Simulate thresholds against local records before enabling a notification | Automated lockdown and per-role enforcement policies |
| Analytics | Compare daily activity, member samples, popular worlds and observed staff hours, export CSV | Complete retention and acceptance data require additional reliable sources |
| Staff | Set 7 or 30 day goals, see measured coverage and record leave | Multiple leave periods and approval workflow |
| Recovery | Verify encrypted local copies and inspect counts before recovery | Full remote settings archives, detailed differences and scheduled destination picker |
| Instances | Review capacity, access, opener, age and recent staff signals | Accurate closure estimate and direct in-room actions |
| Accounts | Inspect current login status, check invitation permission and renew additional logins | Avatar thumbnails, persistent connection history and richer error details |
| Safety | Save local evidence, review recurring reports, dismiss or reopen | Optional external sharing and additional attachment types |
| Automation | Build local alerts and tasks for twelve event types | Service health and scheduled triggers, approved external actions |
| Interface | Search, compact layout, sidebar toggle, notifications, saved column widths and database checks | Full large-roster benchmarks, performance dashboard and remaining layout refinements |

## People and safety

Refresh **Members** to update the local roster. Choose **History and staff notes** on a member, or use **People & safety → Member history**. Choose a result and click **Open member**. The list combines up to 200 recent audit entries with available moderation records, role snapshots, observed joins and notes. The invitation state reflects the group ledger. Use **VRChat profile** for a live profile lookup.

Select **Report** to submit an unverified report. Attach only reviewed text up to 32 KB. Never include passwords or tokens. The optional avatar ID comes from the reporter. Repeated reports do not establish wrongdoing. Reports, notes and leave are stored with the workspace and can be read by people who have access to that database and its backups. No automated enforcement or Discord delivery occurs.

Select staff roles and individuals on **Staff activity**. In **Staff goals**, choose a period and set whole-hour targets. Hosting and observed time are separate. A review indicator means the measured goals were met. Coverage gaps and leave need human review. Saving leave replaces that person's previous interval.

## Analytics and live rooms

Choose a period from today through 365 days. Daily CSV contains aggregate values. Growth uses available recorded member totals. Retention counts joins with no recorded exit during the indicated window. Joining after an invitation is an association, not proof of acceptance. Missing events, limited log coverage and cache refresh dates affect these counts.

The live list requests group instances while visible and checks again every minute. Recent staff signals require local observations in the last five minutes. Unknown capacity and missing staff observations are inconclusive. Verify the world and room number after opening **Review history**.

## Security and automation

Under **Security & rules**, name a rule, choose an event, threshold, window and cooldown. Optionally limit actors to a role configured in Staff activity using current cached membership, or exclude a user ID. Refresh the roster after changing roles. Security events depend on the corresponding monitor. Join and leave thresholds aggregate across the group.

**Simulate** checks recent saved events without writing a rule or changing permissions. Enable only after review. Enabled rules poll every minute for the active group with VRCGT open. Alerts appear in the title bar. Tasks appear in the review list. History keeps up to 250 records per group. An optional rule action requests a stop for Bulk Inviter and Auto Invite on a match. It leaves audit monitoring active. In-flight requests may finish. **Activity centre → Local checks** pauses and resumes the rule and backup schedule checks for this session. Existing Security settings control actual enforcement separately.

## Accounts and recovery

Use **Accounts** to check a single account's invitation permission. Login loaded is the local time the session was loaded or renewed. It cannot predict expiry. [Additional account sign-in](AUTO-INVITE.md#bulk-inviter) uses normal VRChat verification.

**Recovery** covers all groups in the active workspace. Scheduling starts off. If enabled, VRCGT checks at workspace startup and every five minutes while open. A manual copy resets the daily or weekly interval. Optional pre-removal backups run before Kill Switch bulk role removal and stop that operation on failure.

Copies stay in the Backups directory alongside the database. Check available disk space and manage old copies manually. Backups use Windows data protection tied to your current login. The 256 MB size limit applies to protected copies. For larger databases or a different PC, use the existing [storage guide](INSTANCE-HISTORY-AND-STORAGE.md). SQLite working files and temporary verification copies contain unencrypted application data.

1. Choose **Back up now** and wait for verification.
2. Select a copy and click **Verify and compare** to compare audit, membership and security incident row counts.
3. **Recover a copy** creates a separate, unencrypted database after confirmation. It leaves the active database untouched.
4. Use Settings to select a trusted working copy and restart. Review older permissions, background jobs and invitation history before resuming. For individual role assignments use **Restore roles** and review the snapshot checklist.

Recovery only covers data present in the workspace. Save independent copies away from the original disk for hardware failure protection.
