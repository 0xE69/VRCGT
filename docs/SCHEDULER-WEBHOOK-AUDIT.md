# Scheduling and Discord delivery checks

The calendar scheduler prepares post drafts. Instance announcements use a separate destination and approval flow. This reference describes the checks that protect both workflows. [User guide](PUBLICATION-SETUP.md)

## Scheduled drafts

- Startup loads saved rules and drafts. Local checks begin when the operator starts them. A due rule prepares a draft for review.
- Triggers use the event's selected time zone. Invalid zones and ambiguous or nonexistent local times prevent scheduling. Checks skip drafts more than 24 hours overdue.
- Recurrence generation compares the group, name, time zone and occurrence time. Generated children cannot create further recurrences.
- The scheduler serialises updates and checks saved draft identities before writing. A file lock protects concurrent processes. Saving a draft records local state.
- Each publication approval covers one account, group, action, payload and set of image bytes. A changed preview or expired approval needs another review. Image upload and publication have separate outcome records.

[Calendar service](../src/Services/CalendarEventService.cs) · [Approval and publication history](../src/Services/ApprovalPublisher.cs)

## Instance announcements

| Check | Expected behaviour |
| --- | --- |
| Configuration | A destination belongs to a single group. Windows data protection secures it for the current Windows user. The announcement service uses its own configuration independently of audit notifications. |
| Eligibility | The app checks the full instance identity, owner, access level, role restrictions and open state. Incomplete or conflicting information blocks delivery. |
| Review | The operator confirms each message with the destination, server and channel visible. The app rechecks the active session, group, destination and instance before sending. |
| Timing | Background checks run at least two minutes apart. They pause after restart, logout or a group change. A rate limit delays the next attempt and requires fresh approval. |
| Duplicate protection | The local record identifies the group, world, full instance and destination. An interrupted attempt retains its claim across restarts. |
| Confirmation | Discord returns a message ID. The app checks the content, channel and webhook before recording confirmation. An uncertain result stays blocked against automatic redelivery. |

The service suppresses mentions and sends no closure messages. It retains delivery history if an instance disappears from the list. Review the existing message before acting on an uncertain result.

[Announcement service](../src/Services/OpenInstanceAnnouncementService.cs) · [Audit webhook setup](DISCORD-AND-AUDIT.md)

## Offline checks

Run the test projects from the repository root on Windows with the .NET 11 SDK. Both use simulated transports and temporary storage.

```powershell
dotnet run --project tests/SchedulerWebhookTests -c Release
dotnet run --project tests/PublicationTests -c Release
```

The tests cover scheduling, approvals, destination checks, cancellation and persistence. Live delivery depends on the configured account, permissions and destination.

[Release verification](RELEASE-VERIFICATION.md) · [README](../README.md)
