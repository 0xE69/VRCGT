# Inviter hub

Choose the **Active group** first. Group invitations ask a person to join that group. **Friends → Invite to Current Instance** has a different destination and requires a current VRChat session.

## Choose a source

| Tab | Use it for |
| --- | --- |
| **Group** | Find an individual by name or user ID and review the profile. |
| **Instances** | Review people encountered during a visit or across saved instance history. |
| **Friends** | Refresh friends, filter the list and choose a group or current-instance invitation. |
| **Game log** | Review local encounters, membership checks, log files and invitation outcomes. |
| **Bulk inviter** | Review a text list or monitor a SQLite database for user IDs. |

## Instances and encounter history

**Refresh logs** reads local VRChat records. The instance list opens newest first. **Invite from instance** reviews a single room. Expand a room to select individuals, or use **Select this instance** in several rooms and choose **Invite to group**. A person selected in more than one room appears once in the batch.

**All people** includes older encounters without a recorded instance ID. Switching between the room and people views clears selections. A recorded encounter can remain available after the person leaves or the VRChat client closes.

**Current visit only** limits the list to people seen during this visit, including anyone who has already left. Leaving or rejoining ends a batch scoped to that visit. Use **Refresh logs** to review a new visit. The filter is saved between sessions.

**Auto Invite to group** opens a review of the group, account, recipients and filters. The instance list requires a selection unless **Current visit only** is enabled. Check whether the proposed scope includes future encounters. Keep this view open while Auto Invite is active. Changing the filters, selection, group or session stops the run. Auto Invite starts off after a restart.

**Clear history** removes retained encounters across accounts and groups on this computer, including hidden rows. It preserves the original VRChat log files and the separate invitation history.

## Bulk inviter

**Running** beside **Inviter hub** means a Bulk inviter run is active. You can open another workspace page and return to the same source, progress and Stop button. Keep VRCGT open. A group change, logout or application exit stops the run. Existing account, source, permission and rate-limit checks still apply.

Under **Sending accounts**, review the checked accounts. **Add VRChat account** opens a separate sign-in window with the verification methods available for that login, including email codes. **Remember this account on this Windows login** saves the additional session using Windows data protection. Use **Load saved accounts** and select the accounts for this run. **Remove** forgets the selected additional account.

If a saved sign-in expires, stop any active run and choose **Sign in again** beside the affected account. Check the displayed name and user ID. VRCGT checks the remembered sign-in first. If VRChat requests verification, enter only the new code. If the entire session expired, use your username and password. Choose **Use username and password instead** to restart a challenge. VRCGT does not save passwords or verification codes. You can also use this button when the row still says **Ready**. A cancelled sign-in or a different user ID leaves the original account unchanged.

A successful sign-in keeps the row’s selection, timer, sent count and remember preference. Accounts loaded from storage start unchecked. Review the checked accounts before restarting. To renew your main login, sign out of VRCGT and sign back in.

Set **Recipient filters** before starting. The review shows the group and senders. A text list or database feeds one shared queue. Each selected account processes different recipients and keeps its own timer. **Results → Sender** identifies the account that handled a row.

### Text list

Enter one full VRChat user ID per line, or choose **Load text file**. Check the parsed count, choose **Run text list** and review the confirmation.

### SQLite database

1. Select **SQLite database → Choose file**. Choose a source database containing VRChat IDs.
2. Select the **Table** and **User ID column**. The column should contain complete `usr_` IDs. Selecting a file only loads the available tables and columns.
3. Choose **Start SQLite monitoring**. Check the file, table, column, group, senders and filters in the confirmation.
4. The first scan includes existing IDs. VRCGT then checks the source every 60 seconds while monitoring runs. The status shows the last scan, new users and queue size.
5. Use **Stop** to end monitoring. Switching pages can leave the queue running. An invitation already submitted to VRChat may still complete.

VRCGT opens the source read-only. It checks distinct IDs across the selected column, so a new ID in an edited row can also enter the queue. A temporary SQLite lock leaves the queue intact and the next scan tries again. The shared history lives in VRCGT's own database.

### Timing and stops

Each account waits 19–33 seconds between attempts. Three independent rules add pauses based on successful invitations.

| Successful invitations since that rule last fired | Extra wait |
| --- | --- |
| 21–33 | 30–50 seconds |
| 73–102 | 50–160 seconds |
| 150–192 | 200–260 seconds |

VRCGT draws a new threshold and wait for each rule when it fires. Overlapping waits add together. A skipped row adds no delay and advances no counters. A wait from the previous attempt can still apply. Scanning continues while senders wait.

If any selected account encounters a VRChat rate limit, all Bulk Inviter senders pause for 72 minutes or the longer server cooldown. The status shows the local restart time. Keep the app open to resume automatically. Stop cancels resumption. Requests already in flight may finish. Only confirmed non-sends can be retried. The shared pause stays in memory during this workspace session. Changes to the active group, account session, source or filters can also end monitoring.

## Check an invitation outcome

Open **Game log → Invite history**. The local SQLite record is keyed by group ID and recipient ID. All group invitation sources and senders using this database share it across restarts.

| State | Interpretation |
| --- | --- |
| `Sent` | VRChat accepted the invitation. The recipient is skipped for this group. |
| `InFlight` | An attempt is pending or was interrupted. Duplicate sends are blocked. |
| `Unknown` | The attempt may have succeeded. Check VRChat before acting. Repeat sends are blocked. |
| `Failed` | The attempt failed. An automatic run skips it. |
| `NotSent` | Dispatch stopped before sending. A later eligible run can reconsider the recipient. |

A missing profile, unresolved membership or filter exclusion can also produce a skipped result. Check **Detail** in the results for the reason. See the [changelog](../CHANGELOG.md) for earlier versions.

[Group data and caching](../MANAGED-GROUP-REFRESH.md) · [README](../README.md)
