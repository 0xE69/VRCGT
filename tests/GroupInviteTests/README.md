# Group invitation and moderation tests

Run the harness from the repository root on Windows with the .NET 11 SDK.

```powershell
dotnet run --project tests/GroupInviteTests -c Release
```

The harness uses simulated HTTP responses, temporary SQLite databases and compiled WPF controls. A nonzero exit code indicates a failed check. No live account or local VRChat history is required.

## Coverage

| Area | Expected behaviour |
| --- | --- |
| Identity | Exact user IDs and bare UUIDs take the direct lookup path. Ambiguous names remain unresolved. API errors remain distinct from a missing account. |
| Confirmation | The acting account, group and intended recipients agree at review and dispatch. A group change or cancellation prevents the pending action. |
| Moderation | Permission checks and confirmation precede a ban. Opening a user row only displays available actions. |
| Membership | A partial or failed fetch cannot establish that an absent user is a non-member. Callers requesting a complete roster receive an error if the fetch is interrupted. |
| History | The invitation record survives restart and prevents duplicate claims from simultaneous senders or different views. A storage failure after dispatch leaves the claim blocked. |
| Game log | Filters, history and selection use the compiled view bindings. Loading the view leaves the network idle. |

## Interpreting saved test state

The shared SQLite ledger uses the group and recipient as its key. A confirmed send, active attempt or uncertain result suppresses further invitations for that pair across accounts. Older records without a destination group cannot establish which group received an invitation.

A complete membership snapshot reflects a point in time. The list endpoint can exclude its caller, so absence alone cannot classify the caller. Membership errors and missing evidence require an explicit check.

[Invitation outcomes](../../docs/AUTO-INVITE.md#check-an-invitation-outcome) · [Release verification](../../docs/RELEASE-VERIFICATION.md)
