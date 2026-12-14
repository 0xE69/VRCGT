# Group info, member history and saved rosters

Select the group under **Active group**. The name, member graph and roster update independently. Each saved copy belongs to a group ID, so two groups with similar names have separate data.

## Find the graph in 1.2.2

1. Open **Community → Group info**.
2. Find **Member history** directly below the group banner, above **About this group**. The graph tracks total membership. **Online now** shows the latest online count from the VRChat profile.
3. Check **Last scan** under the graph. Use **Data from VRC Search** to open the group's public listing, or **Refresh statistics** to request the latest available figures.

![Member history with a fictional roster growing from 1,800 to 2,691 members](docs/images/member-history.png)

Each point represents a scan of the public listing. The graph covers the available history. **Average daily growth** uses the last 90 days and can be negative. In this fictional example, the group gained 891 members over 90 days, an average of 9.90 per day.

## Choose the right refresh

| Control | Source | When to use it |
| --- | --- | --- |
| **Group info → Refresh** | VRChat group profile and your membership details | The name, icon, description or current counts have changed. |
| **Group info → Load cached** | Last saved group profile | You want the saved details without requesting the profile again. |
| **Member history → Refresh statistics** | Public VRC Search listing | You want a newer scan of membership, online numbers, posts and growth. |
| **Members → Load cached** | Saved SQLite roster | You want to reload the local names, IDs and role assignments. |
| **Members → Refresh** | VRChat member list | Other moderators have made changes, people have joined or left, or you need a fresh list. |

A fresh profile response updates the matching entry in **Active group** by ID, including its name and icon. Group discovery can also update existing entries. Loading a cached profile leaves the saved selector metadata alone. The app keeps your per-group settings when a group changes its name.

## How the roster works

On the first visit to **Members**, VRCGT loads the group's SQLite copy or fetches the roster if the copy is missing. Returning to the same group reuses the loaded rows. Searching by name and filtering by role work on those rows. **Look up ID** is a separate VRChat account lookup.

After VRChat confirms a role addition or removal in **Members**, VRCGT updates the matching saved record. A successful kick or ban there removes the row. If a local write fails, the status tells you to refresh. A refresh interrupted during pagination keeps the previous complete roster available.

A roster can become stale after another user or another screen changes membership. Choose **Members → Refresh** before relying on recent changes. For a point-in-time record, open **Member backup → Create backup**. **View members** opens a searchable saved list. **Compare with live group** checks the current roster and **Restore via invites** lets you review re-invitations.

### Refresh errors in version 1.2.10

In **Manage groups → Add group**, paste a full `grp_` ID or a VRChat group URL. VRCGT checks the group with VRChat before saving it. If an older entry has an invalid ID, add the correct group and select it. Keep the original entry while you review its settings.

Open **Activity centre** and select **Audit monitor** or **Dashboard refresh** to see which request failed. For HTTP 401, sign in again. For HTTP 403, check the selected group's permissions for the affected feature. For HTTP 404, verify the group and account access. Wait before retrying a rate limit (429) or service error (5xx).

## If the graph is missing or looks old

| What you see | What to check |
| --- | --- |
| The page ends after **Group details** | Check **Settings → About VRCGT → Version**. The graph first appears in 1.2.2. [Available releases](https://github.com/0xE69/VRCGT/releases) |
| A blank graph or “No member history available” | Check the group ID and open its public listing. Some listings lack historical samples. Other group tools still work. |
| Different counts in the two panels | The banner uses the VRChat profile. **Member history** uses the public **Last scan**. Refreshing the public data may return the same scan. |
| A saved copy or a retry time | Check the status below the chart. Wait until the displayed time and choose **Refresh statistics**. A failed lookup can leave the previous figures on screen. |

## Data sources and storage

VRCGT checks for saved statistics at startup and when the active group ID changes. It normally reuses a copy saved less than 12 hours ago. Manual refresh bypasses that age check. The app spaces public requests at least 13 seconds apart across groups and honours the service's retry time.

VRCGT requests `GET /api/groups/{groupId}` from `search.vrcwwt.com` with a separate HTTP client. The request uses the group ID and identifies VRCGT by version and repository. VRChat session cookies and the local roster stay out of the request. [VRC Search API](https://search.vrcwwt.com/developers/)

The SQLite database is `%LOCALAPPDATA%\VRCGroupTools\vrcgrouptools.db`. The profile, statistics and roster use separate keys, respectively `group_info_{groupId}`, `vrc_search_stats_{groupId}` and `group_members_{groupId}`. The database also holds invitation history. Use the refresh controls to replace individual saved copies.

[Back to the README](README.md) · [User search and moderation](USER-SEARCH-MODERATION.md)
