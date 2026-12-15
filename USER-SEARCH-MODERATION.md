# Membership and moderation

First check **Active group** in the sidebar. The profile belongs to a VRChat account. Membership, roles and moderation actions apply to the group you selected.

## Find the right person

- **Members** searches the loaded roster by display name or user ID. Use **Role** to narrow the list. Choose **Refresh** if membership has changed since the last local copy.
- **Members → Look up ID** resolves an exact `usr_` ID or dashed UUID through VRChat. A successful lookup confirms the account exists. Check membership separately.
- **User search** accepts a name or user ID. Press **Enter** or choose **Search** and select the matching profile. Compare the ID when several accounts have the same display name.
- **Bans** separates group and instance bans. Use **Refresh** to check current entries or **Load cached** for the saved list.

## Inspect membership and saved backups

From version 1.2.10, **Members → Role** shows role names from the selected group. Choose a member and open **View profile** for their join date, roles and **Copy ID**. **Load cached** uses locally saved names. **Refresh** retrieves the latest roster and roles. If a role is unavailable, VRCGT keeps its membership ID for filtering and disables changes to that role.

In **Member backup**, choose **View members** beside a saved date. Search by display name, user ID or role. The list opens locally and keeps role names recorded in the backup. Older entries that contain only IDs use the group's saved role names where possible. **Back to backups** returns to the list.

Choose **Compare with live group** to fetch the current roster. **Missing only** shows people in the backup who are absent from the current group. Search and display filters do not change restore recipients. **Restore via invites** is a separate action with its own confirmation.

## Review a change

In **Members**, select the name to open **Member details**. Check **Current roles**, then use **Assign role → Add** or the remove control next to an existing role. After VRChat accepts a change here, VRCGT updates the saved roster. Use **Members → Refresh** to pick up changes made in **User search** or elsewhere.

**User search** offers role and kick controls for members. A non-member profile can still offer **Invite to group** and **Ban from group**. Check the group, account ID and proposed action in the moderation dialog. VRChat checks the acting account's permissions.

Use **Audit logs** to review the actor, target, time and event type. A role assignment or removal goes to **Member events** in Discord. Creating or deleting a role goes to **Roles**.

## Join requests and badge scans

**Join requests → Refresh** loads applications. Set **18+ only** to show requests with a verified badge. For manual decisions, select rows and use **Approve selected** or **Reject selected**. With **Start monitoring** and **Auto-accept** enabled, VRCGT accepts requests that pass the active filters. Check the filters and interval before turning it on.

In **Badge scanner**, confirm the group ID and choose **Start scan** for a new check or **Load cached** to review the saved scan. Results appear as the scan progresses. **Unknown** means the check did not establish a badge status. The **Not verified** filter excludes unknown results.

- **Copy filtered** copies the current filter. **Export CSV** writes all scan results.
- Selections persist when you change filters. **Kick selected** applies to the full selection. Check the count or use **Clear selection** before choosing a different set.

## Activity limits and recovery

In **Security → Activity limits**, each action has its own **Watch** switch, **Threshold** and **Minutes**. **Group bans** and **Preemptive bans** have separate limits. When investigating an alert, compare unique audit events for that actor within the configured time window. **Automatically remove roles** enables a response in addition to monitoring. Review the owner restriction, trusted users and alert destination before choosing **Save changes**.

| Goal | Where to go |
| --- | --- |
| Find people missing from a group | In **Member backup**, select **View members → Compare with live group**. Review **Only restore missing members** and the recipient list before confirming **Restore via invites**. A recipient must accept to rejoin. |
| Review bulk role changes | In **Kill switch**, choose **Load members with roles**, select the roles and people, then **Review role removal**. The review shows the scope before you confirm. |
| Recover saved role assignments | In **Kill switch → Restore roles**, select **Choose users** beside the snapshot you need. Check the users, adjust individual roles, then choose **Review selection**. Verify the group and user IDs before choosing **Restore selected roles**. |

Each snapshot starts with nobody selected. Search by name or user ID. **Select shown** adds everyone matching the search. Clearing the search keeps your choices. **Clear all** resets every selection, including hidden rows. The review lists everyone selected across searches.

A snapshot records the roles held before removal. It may include roles the user still has. Roles already marked as restored in this snapshot are read-only. Failed assignments remain selected so you can review them again.

[Group data and refresh controls](MANAGED-GROUP-REFRESH.md) · [Audit logs and Discord](docs/DISCORD-AND-AUDIT.md) · [README](README.md)
