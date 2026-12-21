<h1 align="center">
  <img src="docs/images/vrcgt.png" alt="VRCGT — VRChat Group Tools" width="100%">
</h1>

<p align="center">
  <strong>A Windows workspace for VRChat group owners and moderators</strong><br>
  Review join requests, manage roles, plan events and follow group activity across your communities.
</p>

<p align="center">
  <a href="https://github.com/0xE69/VRCGT/releases/latest"><strong>Download</strong></a>
  &nbsp;·&nbsp; <a href="#guides">Guides</a>
  &nbsp;·&nbsp; <a href="CHANGELOG.md">Changelog</a>
  &nbsp;·&nbsp; <a href="#support">Support</a>
</p>

## Quick start

1. **Install** on 64-bit Windows 10 or 11. Run the Setup installer. For a portable copy, extract the ZIP and open `VRCGroupTools.exe`. Both include the .NET runtime.
2. **Sign in** with your VRChat account. If prompted, choose an available verification method and enter the code from your email, authenticator app or recovery list.
3. **Choose a group** under **Active group**. To add one, select **Manage groups → Add group** and paste the full group ID. Your VRChat permissions determine which actions are available.

VRCGT checks for updates at startup. Check your version under **Settings → About VRCGT**. [Update help](docs/UPDATE-RELEASE.md#find-an-update)

## Inside the workspace

**Dashboard** opens after sign-in. Review membership, online activity, occupancy and pending requests. Select **Background** to open **Activity centre**, check recent service activity or stop automation for the session.

[![Dashboard with sample membership data and service status](docs/images/dashboard.png)](docs/DASHBOARD-AND-ACTIVITY.md)

Open **Group info** to see **Member history** directly below the group banner. The graph tracks total membership over time. The banner shows the current online count separately.

![Example member history chart with a 90-day trend and a separate Refresh statistics button](docs/images/member-history.png)

*This preview uses fictional data. Member history requires version 1.2.2 or later.* [Check release availability](https://github.com/0xE69/VRCGT/releases)

<table>
  <tr>
    <th width="50%">Audit logs</th>
    <th width="50%">Discord webhooks</th>
  </tr>
  <tr>
    <td valign="top">
      <a href="docs/images/audit-logs.png"><img src="docs/images/audit-logs.png" alt="Example audit log showing join, role change, instance and leave markers" width="100%"></a>
      <p>Spot joins and leaves by their <strong>+</strong> and <strong>−</strong> markers. Filter by date, event or person to review a change.</p>
      <a href="docs/DISCORD-AND-AUDIT.md#read-the-audit-view">Audit guide →</a>
    </td>
    <td valign="top">
      <a href="docs/images/webhook-setup.png"><img src="docs/images/webhook-setup.png" alt="Webhook setup with separate fields for member events, roles and instances" width="100%"></a>
      <p>Route member activity, role updates and instance events to the right channel for each group.</p>
      <a href="docs/DISCORD-AND-AUDIT.md#set-up-a-channel">Webhook setup →</a>
    </td>
  </tr>
</table>

## Companion

Open **Companion** in the title bar to manage your library, search by name or ID, view observed activity and build dashboards. The [Companion guide](docs/COMPANION.md) covers live rooms, inbox actions, SteamVR, creator tools, photo tagging, startup and recovery, and data transfer.

## Operations preview

Version 1.3.0 adds a second window for member history, staff goals, safety reports, analytics, live rooms, security simulations, account checks and database recovery. Open **Operations** in the title bar or press **Ctrl+K** to find a page. See the [operations guide](docs/OPERATIONS.md) for limits, storage and review steps.

## Guides

| Guide | What you can do |
| --- | --- |
| [Dashboard and Activity centre](docs/DASHBOARD-AND-ACTIVITY.md) | Explore trends, inspect service status and manage background jobs. |
| [World Explorer](docs/WORLD-EXPLORER.md) | Browse 24 illustrated themes in Instance creator, filter by capacity or Quest support and save favourites for each group. |
| [Instance history and database backups](docs/INSTANCE-HISTORY-AND-STORAGE.md) | Find the opener, review local joins, prepare a new room and move the SQLite workspace. |
| [Feature review and roadmap](docs/ROADMAP.md) | Check what is available, current limits and proposed next steps. |
| [Group info](MANAGED-GROUP-REFRESH.md) | Refresh the profile, membership graph or saved roster separately. |
| [Staff & safety](docs/STAFF-AND-SAFETY.md) | Select roles and people, compare observed visits with hosting time, export staff summaries and review local avatar references. |
| [Membership and moderation](USER-SEARCH-MODERATION.md) | View profiles, filter members by role name, search saved backups and compare them with the live group. |
| [Inviter hub](docs/AUTO-INVITE.md) | Choose an invitation source, monitor a SQLite list and check past results. |
| [Posts and events](docs/PUBLICATION-SETUP.md) | Schedule an event, save a draft and review each publication. |
| [Audit logs](docs/DISCORD-AND-AUDIT.md) | Choose a channel for each event type and investigate missing notifications. |
| [Auto closer](docs/AUTO-CLOSER.md) | Protect instances opened by specific members and check the opener before automatic closure. |
| [Security incidents](docs/DISCORD-AND-AUDIT.md#security-incidents-and-role-recovery) | Review ban limits and restore roles removed by the security monitor. |

## Data and privacy

**Members** opens the group's saved SQLite roster and updates it after successful role edits, kicks and bans made there. Choose **Refresh** to retrieve changes made elsewhere. An interrupted download preserves the last complete roster.

<details>
<summary><strong>Storage and external services</strong></summary>

- **Dashboard** · Local SQLite keeps hourly member and online totals per group. Refreshing removes readings older than 31 days. Activity centre history is kept in memory for the current group session.
- **Staff & safety** · Saving a team enables local attendance reports using this PC's VRChat logs and cached group audits. Avatar checks run on demand and match IDs against a local watchlist. [See a sample report and data controls](docs/STAFF-AND-SAFETY.md)
- **Local storage** · The default data folder is `%LOCALAPPDATA%\VRCGroupTools\`. Version 1.2.8 brings settings, drafts and delivery history into the main SQLite database alongside rosters and shared invitation history. Keep exported copies private.
- **VRChat** · Account sign-in, group data and moderation actions use the VRChat API.
- **VRC Search** · Starting in 1.2.2, VRCGT requests public statistics using the active group ID. It normally reuses the saved figures for 12 hours. **Refresh statistics** requests a new copy. [How the graph works](MANAGED-GROUP-REFRESH.md#data-sources-and-storage)
- **Discord** · Configured integrations can send audit notifications, approved instance announcements and presence details.
- **GitHub** · The updater checks published releases and downloads an update after confirmation.

</details>

## Development

Build from the repository root on Windows with the latest stable [.NET 11 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) (11.0.101 or newer). The UI suite renders the app with sample data and writes a gallery to `installer/Output/ui-review/index.html`.

```powershell
dotnet build src/VRCGroupTools.csproj -c Release
dotnet run --project tests/UiTests -c Release
```

[Windows build](https://github.com/0xE69/VRCGT/actions/workflows/build.yml) · [Interface review](docs/INTERFACE-REDESIGN.md) · [Regression suites](docs/RELEASE-VERIFICATION.md) · [Packaging and updates](docs/UPDATE-RELEASE.md)

## Support

Select **Support** in the sidebar footer or sign-in window to open the community Discord. Use **Report a bug** to review sanitized diagnostics and save an encrypted file for Pɪxᴇʟ. Send the file privately. Keep raw logs, databases, settings and credentials out of public posts. [Private report guide](docs/PRIVATE-REPORTS.md)

---

VRCGT is an independent community project unaffiliated with VRChat Inc. [MIT license](LICENSE)
