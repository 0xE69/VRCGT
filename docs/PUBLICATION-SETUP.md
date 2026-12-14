# Group posts, calendar events and instance announcements

Select the group in **Active group**. Each approval covers one item for the account and group shown in the review. A calendar event, a group post and a Discord announcement each need their own approval.

## Calendar events

1. Open **Operations → Calendar events**. Enter the event name, description, category, platforms, languages and visibility. Match the event group to the sidebar.
2. Set **Starts**, **Ends** and **Time zone**. Review **Notify members** and recurrence. If a time falls in a daylight-saving gap or occurs twice, choose an unambiguous time.
3. Optionally choose **Browse** for a local thumbnail. The publisher accepts a single-frame PNG up to 10 MiB and 4096 × 4096 pixels. Selecting the file keeps it local until approval.
4. Choose **Save local draft**. For an existing event, choose **Open draft** on the occurrence you want.
5. Choose **Review event**. Verify the account, group, event dates in UTC, audience, notification choice, image and payload. Confirm that exact occurrence or cancel to edit.

Each recurrence has its own identity. **Review event** creates an event. For another occurrence, **Create again** makes a copy that needs a separate review. **Delete local** removes the local copy only. **Sync from VRChat** retrieves remote events.

## News and group posts

| Task | Steps |
| --- | --- |
| Write a text post | Open **Group posts → New post**. Enter the title and message, choose visibility and notification settings, then select **Create post** to review. |
| Edit an existing post | Open its editor and select **Update post**. Check the target ID. The preview replaces the existing content and artwork. A text-only update removes the old image. |
| Prepare a post with a PNG | In **Calendar events → News drafts**, choose **New draft** and **Choose image**. Check the audience and **Notify group members**. Select **Save draft** to keep it locally or **Review & publish post** to review it for publication. |
| Prepare a scheduled draft | In **Calendar events → Scheduled post drafts**, choose **New rule**, set the group, trigger, offset and message, enable **Prepare drafts automatically** and choose **Save rule**. |

**Check due / refresh drafts** runs a single check. **Start local checks** continues preparing drafts while active. Checks start paused after restart. Use **Open draft for review** on a ready item to load it into **News drafts**. A saved artwork reference may need a local PNG or an explicit choice to remove the previous image.

Approvals expire after five minutes. Changes to the account, session, group, content, artwork, audience, notification choice or event details invalidate the preview. VRChat checks the relevant announcement or calendar management permissions. Selecting notifications requests delivery from VRChat. Publication confirmation verifies the item itself.

## Publication history

Open **Calendar events → Publication history → Refresh publication history** for the selected group. Artwork upload and publication have separate outcomes. For example, an uploaded image can have a confirmed file ID even if creating the post failed.

| State | Meaning and next step |
| --- | --- |
| `Confirmed` | VRCGT retrieved the returned item and verified its contents. |
| `SentUnverified` | The service returned an ID, but VRCGT could not verify the item. Check that ID in VRChat before considering another action. |
| `Unknown` | The request may have completed. Check VRChat and keep the original history entry. |
| `InFlight` | The attempt is active or was interrupted. The claim persists across restarts. |
| `Rejected` | The service rejected the request. Check permissions or the displayed cooldown and reconcile the draft with VRChat. |
| `NotSent` | The action stopped before dispatch, for example after cancellation or a failed permission check. |
| `NotRequired` | The publication required no image upload. |

The 1.2.6 preview imports attempt records from `publication-effects.db` into the [SQLite workspace](INSTANCE-HISTORY-AND-STORAGE.md). Earlier releases need that separate file backed up. Attempt history protects against repeated submissions of the same draft. Reopening a draft cannot resolve an uncertain prior result. A confirmed post update can be followed by a new, separately approved edit.

## Instance announcements

1. Open **Workspace → Discord → Instance announcements** and verify the displayed group.
2. Turn on **Prepare local drafts**, paste that group's **Discord webhook URL** and choose **Save destination**. VRCGT protects this separate destination for the current Windows user. It does not inherit audit webhook URLs.
3. Choose **Start checks**. Every two minutes, VRCGT looks for verified open group-public instances. **Refresh status** displays available drafts.
4. Choose **Review messages**. Check the server, channel, instance and text for each draft before approving. The app rechecks the destination, instance and session before delivery.

**Pause** stops the checks for this session. **Disable for group** turns off the group's opt-in. Restarting, signing out or switching groups pauses checks. A closed or stale instance, changed destination or expired approval blocks delivery. A rate-limited message needs fresh approval after the cooldown. Announcement history, imported from `instance-announcements.db` in the 1.2.6 preview, helps prevent repeat announcements for the same instance and destination.

[Discord audit notifications](DISCORD-AND-AUDIT.md) · [Scheduling and delivery checks](SCHEDULER-WEBHOOK-AUDIT.md) · [Publication implementation](../src/Services/ApprovalPublisher.cs) · [README](../README.md)
