# Auto closer

Use **Auto closer** to apply age gate, region and access rules to the active group's instances. Members on the **Opener whitelist** can open instances that bypass these automatic rules. Joining someone else's instance does not protect it.

## Whitelist one or more openers

1. Select the group in **Active group**. Open **Auto closer**.
2. Choose **Add me** to protect instances opened by the signed-in account.
3. Enter another member's name or full VRChat user ID and choose **Find members**. Check the ID beside each matching name before selecting **Add**. Repeat for any other members.
4. Use **Refresh** under **Active instances** to check openers before starting. Set the closing rules, enable **Automatic closing** and use the play button to start checking.

The whitelist saves immediately for this group. A name search uses the saved SQLite roster. If it is missing or stale, open **Members → Refresh**. A full user ID missing from the roster triggers a membership check with VRChat.

Hover over a saved name to see the account ID. Select the **×** beside it to remove protection. The next check can close that member's instances if they break a rule. The **Close** button remains a manual override.

## How VRCGT checks the opener

VRCGT matches the active group's full world and instance location to a recent `group.instance.create` audit record. It compares the actor's VRChat user ID with the whitelist. Display names can change or match another member's name.

With at least one member whitelisted, VRCGT checks the local audit cache and requests recent creation events if a location is missing. To avoid using an old record for a reused location, events older than 24 hours are ignored. If records are missing, conflicting or inaccessible, the instance stays open and VRCGT checks again on the next pass. Check the signed-in account's permission to view group audit logs if this persists.

An empty whitelist restores normal enforcement without an opener lookup. Switching groups or signing out stops monitoring. Check the selected group's list before restarting. The closing rules themselves remain shared across groups.

[Back to the guide](../README.md) · [Audit logs](DISCORD-AND-AUDIT.md)
