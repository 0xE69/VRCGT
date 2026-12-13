# Staff & safety

Available from **v1.2.4**. Use this page to review how much time staff spent in the group's instances, how much of that time they hosted, and how long their rooms stayed open.

**Attendance is limited to what this PC observed.** An empty timeline can mean that nobody on this PC was in the same instance, the relevant logs were unavailable, or the selected person was absent. Check with staff before drawing conclusions.

## Set up a team

1. Select the managed group. Open **Members → Refresh** to get a current roster, especially after changes made outside VRCGT.
2. Open **Staff & safety → Staff setup**. Select one or more staff roles, add individual members, or do both. Search by name or user ID, select a match and choose **Add**. **Add me** includes your signed-in account.
3. Tell staff what is recorded. Choose **Save team** to include available observations from the last 30 calendar days. For a fresh start, use **Clear history** before saving the team.
4. Open **Attendance** and choose **Today**, **Last 7 days** or **Last 30 days**. Select a person to inspect individual visits. Check **Show rooms opened** to see their instance records.

VRCGT counts each user once, even if several roles match. The report applies the current saved roster to the entire period. It does not reconstruct past role assignments. Refresh **Members** after roster changes, then choose **Refresh** on this page to update the report and reload the role list.

The report refreshes every 60 seconds while this group is selected, even on another page. Switching groups or signing out ends that session. To stop collecting for a group, clear all role selections, remove the individual entries and choose **Save team**.

![Fictional attendance report with individual visits and hosting times](images/staff-activity.png)

## Read the numbers

| Field | What counts |
| --- | --- |
| Observed | Time between a staff member joining and leaving a confirmed group instance in local VRChat logs. Observation also ends when the local client leaves or changes rooms. An unfinished visit ends at the last complete timestamp in the file. |
| Hosting | The part of an observed visit during which a matching group audit record identifies the person as the instance opener. Missing or conflicting evidence appears as **Unknown** in the timeline. |
| Staff hours | Each person's observed time added together. Overlapping visits for the same person count once. |
| Coverage | Time when at least one selected staff member was observed. Two people present together for an hour give two staff hours and one hour of coverage. |
| Timed / opened | Instances with a matching close record out of all instances opened by that person during the period. |
| Room hours | Total lifetime of timed rooms, including time after the opener left. **No close record** means the room contributes no duration. |

For example, a room opens at 18:00, its opener is observed from 18:10 to 18:45 and it closes at 20:00. The report shows 35 minutes of hosting and two room hours. If the opener was never observed, the room still appears under **Show rooms opened**.

Times display in the PC's local time zone. The report uses saved **Audit logs** for opening and closing events. Check that those records are available if room details are missing. **Export CSV** writes the selected period's per-person totals, user IDs, counts and durations in seconds. The unknown-opener count helps distinguish incomplete evidence from zero confirmed hosting.

## Review avatar references

1. Open **Avatar review** and choose **Scan logs**. This runs on demand, even without a staff team.
2. Select an avatar ID or enter a full `avtr_` ID, add a short local note and choose **Save ID**. Each group has its own watchlist.
3. Use **Watchlist only** to narrow the results. Check the number of references and the last timestamp. Choose **Remove** to take a selected ID off the list. Scan again to include newer logs.

A reference means a local avatar data load or save mentioned that exact ID during a confirmed visit to the group. Repeated references may concern the same avatar. A match cannot identify the wearer or prove an avatar caused a crash. An empty scan gives no assurance of safety. VRCGT does not download or execute avatars, issue warnings to other people or take moderation actions based on matches.

VRChat explains its [avatar security checks](https://help.vrchat.com/hc/en-us/articles/31264259544211-My-avatar-is-showing-Security-Checks-Failed) and [performance ranks](https://creators.vrchat.com/avatars/avatar-performance-ranking-system/). If you have evidence of harmful content, follow [VRChat's reporting guidance](https://help.vrchat.com/hc/en-us/articles/43984755280403-Reporting-Avatars-and-Worlds).

## Local data and removal

- VRCGT stores team choices and watchlist notes in local group settings. Avatar scan results stay in memory until the next scan, group change or sign-out.
- Local SQLite stores selected staff IDs, visit times, the reason each observation ended and a room key with hashed instance modifiers. The report trims this history to the last 30 calendar days on refresh. Inactive groups may keep older records until refreshed.
- **Clear history** removes this group's saved visit history and sets a new start date so older visits stay excluded on rescans. It leaves VRChat logs, audit records, team choices, watchlists and exported CSV files intact.
- Keep exports private. This page does not send staff reports or watchlists to Discord or publish them to the group.

[Back to VRCGT](../README.md) · [Audit logs](DISCORD-AND-AUDIT.md) · [Member refresh](../MANAGED-GROUP-REFRESH.md)
