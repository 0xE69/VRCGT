# Discord webhooks and audit logs

Use **Discord → Webhook setup** to send new audit events to a Discord channel. Use **Discord → Instance announcements** for individually reviewed announcements about open instances. **Support** in the footer opens the VRCGT community Discord.

## Set up a channel

1. In Discord, open **Server Settings → Integrations → Webhooks**. Create a webhook or select an existing one, check its channel and copy the webhook URL. [Discord's webhook guide](https://support.discord.com/hc/en-us/articles/228383668-Intro-to-Webhooks)
2. In VRCGT, confirm the **Active group** and open **Workspace → Discord → Webhook setup**.
3. To use one channel, paste its URL into **Shared webhook** and click **Use for all categories**. If only one URL is already configured, leave the shared field blank to reuse it. Confirm before replacing different destinations. This saves all eight URLs for the active group and keeps your event choices. You can still edit individual categories afterwards.
4. Choose the events you want or click **Select all events**. After upgrading, enable **Instance Kick** and **Instance Announcement** under **Instances** if you want those notifications.
5. Choose **Save webhooks**. Read the status above the categories for any missing destination. The form also saves edits as you make them.
6. Open **Operations → Audit logs** and check **Auto-refresh** at the bottom. The play/pause control toggles polling. Check the next matching event in both the log and the chosen Discord channel.

![Webhook setup with the Member events URL field and event checkboxes](images/webhook-setup.png)

### Test a webhook immediately

Click **Test webhook** beside **Shared webhook** to send one **VRCGT webhook test** message. You can paste a URL here and test it before applying it to all categories. If the field is empty, VRCGT reuses the only distinct URL entered in the category fields. With multiple destinations, click **Test** on a specific category instead.

Testing works while audit polling is paused and with all events unchecked. The result appears above the categories. A confirmation means Discord returned a message ID for that webhook. If delivery is unconfirmed, check the channel before trying again. The test leaves event selections, saved URLs and audit history unchanged.

### Choose a category

| Webhook field | Events |
| --- | --- |
| **Member events** | Joins, leaves, kicks, bans, unbans and changes to a member's roles |
| **Roles** | Creation, editing or deletion of a role |
| **Instances** | Creation, deletion, opening, closing, warnings, kicks and in-instance announcements |
| **Group settings** | Changes to the group |
| **Invitations and requests** | Sent, accepted or rejected invitations and join requests |
| **Announcements** | Announcements posted or deleted |
| **Gallery** | Items added or removed |
| **Posts** | Posts created or deleted |

Each managed group has its own URLs and event choices. Multiple categories can share a channel. For an enabled event, VRCGT checks the category URL first, then a legacy group URL, then a global URL if one is configured. To stop a notification, clear its event checkbox and save.

Treat webhook URLs as private. Focusing the field reveals the URL. Earlier versions store category settings in `settings.json`. From version 1.2.8 they also appear in the SQLite database and its backups. Keep all copies out of screenshots and support requests.

### Rate limits

When Discord returns HTTP 429, VRCGT waits for [Discord’s retry interval](https://docs.discord.com/developers/topics/rate-limits) and retries up to three times. If the response has no timing information, the waits are 2, 4 and 8 seconds. Other HTTP failures and network timeouts do not trigger automatic retries.

Audit polling continues during the wait. Pausing the audit monitor, changing groups or exiting VRCGT cancels pending audit retries. Changing the destination or disabling the event prevents another attempt. Pending retries stay in memory and do not replay after restart. Check **Activity Centre** for failed deliveries.

## Read the audit view

![Audit log example showing a green plus for a join and an amber minus for a leave, with the actor, target and time](images/audit-logs.png)

This example uses fictional names and activity. In 1.2.2, the stripe and symbol give you a quick way to scan the list. Use the full event type under the description to distinguish similar events.

| Marker | Meaning |
| --- | --- |
| Green **+** | Joined the group |
| Amber **−** | Left the group |
| Red **↗** | Kicked |
| Red **⊘** | Banned |
| Teal **↶** | Unbanned |
| Purple tag | Role event |

Use **Search logs**, **Event type**, **From** and **To** to narrow the list. **Clear** removes the search and event filters and restores the last 30 days. **Refresh** checks for recent activity. **Fetch history** retrieves earlier records. **Export logs** saves the full loaded list as CSV or JSON, including entries hidden by the current filters.

### Security incidents and role recovery

**Security → Monitor activity** applies the same alert limits across groups. Group bans and preemptive bans have separate counters. When VRChat supplies no membership fields, VRCGT checks the audit description for a preemptive ban. An instance kick has its own counter. Repeated polling of the same audit ID does not add to a counter.

Starting with 1.2.2, automatic role removal defaults to off, including for upgrades from versions with the old global switch. To enable it for the selected group and signed-in account, turn on **Automatically remove roles**, select **Save changes** and confirm. Only activity after confirmation qualifies for removal. The signed-in account and group owner are protected. **Require owner role** checks ownership with VRChat. Removing roles requires a verified member record. VRCGT keeps its own matching role changes in the audit history and excludes them from the role-removal limit.

To review and undo a removal, select the original group and open **Security → Recent incidents**. The list covers the past 30 days.

1. Choose **Restore permissions** on the incident that removed the roles. Earlier incidents work if VRCGT recorded the removed role IDs. An alert with no removal has no restore button.
2. Check the group, member, and missing roles. Cancel to leave the member unchanged. Confirm to assign the listed roles using your signed-in account's VRChat permissions.
3. Check the result. Existing roles stay in place. VRCGT saves each successful assignment and marks the incident resolved when all recorded roles are accounted for. After a partial failure, retry to review the remaining roles. A deleted role cannot be restored by name.

The original incident remains in the history. Restoring role assignments does not reverse a ban or transfer group ownership.

### When a message is missing

- **The event is missing from Audit logs.** Check the active group, date range, filters and status line. A session, permission, connection or rate-limit error can leave cached rows visible. Follow the retry time if shown.
- **The event is visible but Discord is quiet.** Check the matching category, event checkbox and webhook channel. VRCGT forwards newly discovered events within the configured notification window, which defaults to ten minutes. Fetching older history or changing a webhook does not replay saved rows.
- **The wrong channel received the event.** Check the active group's category destination and any older fallback URLs. For a role assigned to a person, check **Member events** first.
- **A security alert differs from the Discord count.** **Security** uses its own per-action time windows and tracks unique audit IDs across polls and restarts. Loading historical records does not trigger moderation.

For open-instance messages, configure the separate destination and use **Review messages** before sending. [Instance announcement setup](PUBLICATION-SETUP.md#instance-announcements) · [README](../README.md)
