# Dashboard and Activity centre

Available from **v1.2.5**. Sign in and select a managed group in the sidebar. The Dashboard is the first page you see. **Activity centre** is directly below it.

## Dashboard

![Dashboard with group totals, membership trends and service status using fictional data](images/dashboard.png)

Select a card to open its workspace. Use **Refresh** for a new check. Automatic checks run every five minutes while the Dashboard is visible. Returning after a minute or more also requests an update. The Dashboard shares the group profile request with Group info.

| Card | How to read it |
| --- | --- |
| Members | Current membership compared with the latest recorded point from the previous local calendar day. A missing baseline is labelled. |
| Online | Online group members across VRChat. A member can be online outside a group instance. |
| Instances | Number of returned group instances and combined occupancy. Select the card to open Auto closer. |
| Join requests | Requests returned by the same list endpoint as the Join requests page. The Dashboard does not approve requests or start the monitor. |
| Security | Unresolved incidents recorded for the selected group over the past 30 days. Open Security to review the evidence. |
| Background | Active services and activity that needs attention. Select this card to inspect individual services. |
| VRChat API | Result of the three Dashboard checks for the group profile, instances and requests. The timestamp shows the last successful check in this session for the selected group. |

A dash indicates an unavailable figure. A partial check can mean the account lacks permission to read a particular list. Review the relevant page and retry. Some figures can change between checks.

### Explore the chart

Choose **Last 7 days** or **Last 30 days**. Hover over the chart to inspect the closest value and local time.

- **Membership** combines [public membership history](../MANAGED-GROUP-REFRESH.md) with local profile readings.
- **Online** uses only local readings. A single point is normal after the first refresh. Gaps between readings can include time when VRCGT was closed.
- **Joins** and **Departures** count matching events in saved group audit logs. Repeated event IDs count once. The chart can only show events in the local cache. A day with zero recorded events may have incomplete coverage. See [Audit logs](DISCORD-AND-AUDIT.md) for history and access checks.

Local SQLite keeps the latest reading per UTC hour for each group. Each reading contains the timestamp and available member and online totals. Refreshing trims readings older than 31 days. This chart does not store individual online identities.

## Activity centre

Keep VRCGT open or minimize the window while services run. The current **Close** button exits the application even when the tray preference is saved.

![Activity centre with service controls and a sample failed check](images/activity-centre.png)

**Select a row** for its description and up to 30 recent activity summaries. **Open** goes to the relevant page, including the correct Inviter hub tab. Use the service's own page to review settings and start actions that can affect other people.

The table samples local state once per second. **Last activity** shows the last observed change or reported check. **Next check** can be a local time, an interval or an event that triggers the service. Session history clears on a group change or sign-out. It is a short activity record and may miss very brief changes.

| Service | Control and scope |
| --- | --- |
| Audit monitor | Pause here or resume in Audit logs. A paused monitor stays paused across navigation. Manual refresh while paused can read and cache entries without processing security or audit deliveries. |
| Security monitor and audit webhooks | Listen to the audit monitor. Pausing audits also suspends these checks. Review individual settings in Security or Discord. |
| Auto closer | Stop automatic checks. Review opener exemptions and restart in Auto closer. |
| Bulk inviter and instance auto invite | Stop the active run. Review the source and recipients in the appropriate Inviter hub tab before starting another run. |
| Join requests | Stop monitoring and prevent further automatic approvals from that run. |
| Staff attendance and Dashboard refresh | Pause or resume each independently. [Staff setup](STAFF-AND-SAFETY.md) determines which people are included. |
| Instance previews and calendar drafts | Pause local preparation. Review and restart in Discord or Calendar events. |
| Member backup | Shows manual backup or restore activity. There is no scheduled backup job. |

**Stop all automation** asks for confirmation. It stops the background jobs together, including security monitoring and audit webhook delivery. In-flight requests may finish. Manual actions, backups and restores stay independent. Saved settings remain unchanged, so normal startup behaviour applies when VRCGT starts again. To resume in the same session, re-enable only the jobs you need.

[README](../README.md) · [Audit and webhook settings](DISCORD-AND-AUDIT.md) · [Update guide](UPDATE-RELEASE.md)
