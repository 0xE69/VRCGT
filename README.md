<h1 align="center">
  <img src="docs/images/vrcgt.png" alt="VRCGT — VRChat Group Tools" width="100%">
</h1>

<p align="center">
  <strong>Run your VRChat group from one Windows app.</strong><br>
  Find a world for tonight, line up a host and review the event afterwards.
</p>

<p align="center">
  <a href="https://github.com/0xE69/VRCGT/releases/latest"><img alt="Download the latest Windows release" src="https://img.shields.io/github/v/release/0xE69/VRCGT?style=for-the-badge&amp;label=Download%20for%20Windows&amp;labelColor=242039&amp;color=7554d9"></a>
  <a href="https://discord.gg/conclavevr"><img alt="Get support on Discord" src="https://img.shields.io/badge/Discord-Support-5865F2?style=for-the-badge&amp;logo=discord&amp;logoColor=white&amp;labelColor=242039"></a>
</p>

<p align="center">
  <a href="#get-started">Get started</a> &nbsp; · &nbsp;
  <a href="#host-an-event">Host an event</a> &nbsp; · &nbsp;
  <a href="#moderate-your-group">Moderate your group</a> &nbsp; · &nbsp;
  <a href="#data-and-privacy">Data and privacy</a> &nbsp; · &nbsp;
  <a href="#build-from-source">Build from source</a>
</p>

## Get started

[**Download the latest release**](https://github.com/0xE69/VRCGT/releases/latest) for Windows 10 or 11, 64-bit. Both editions include the .NET runtime.

| Choose | What to do |
| --- | --- |
| **Setup** · recommended | Open the file ending in `Setup_<version>.exe` and follow the installer. |
| **Portable ZIP** | Extract the entire `win-x64.zip` archive, then run `VRCGroupTools.exe`. |

Sign in to VRChat and complete verification if prompted. Choose your **Active group** in the sidebar. If it’s missing, open **Manage groups → Add group** and paste its full `grp_…` ID. Your VRChat role determines what you can do.

**Start on the Dashboard.** Select **Join requests** to review the queue or **Group health** to check invitation holds, roster conflicts and differences from your latest encrypted backup. Press **Ctrl+K** to jump to another page.

[![Dashboard showing membership growth, current instances, pending requests and the next staff handover](docs/images/dashboard.png)](docs/images/dashboard.png)

<p align="center"><sub>All screenshots use sample data. Select any image to open it at full size.</sub></p>

## Host an event

**Where should we go tonight?** Open **Instance creator → World Explorer**. Browse 24 themes, filter for Quest support and capacity, or try **Surprise me**. Save the worlds your group keeps coming back to.

[![World Explorer with 24 illustrated themes including Cozy, Games, Karaoke and Nightlife](docs/images/world-explorer.png)](docs/images/world-explorer.png)

| Before the event | During the event | After the event |
| --- | --- | --- |
| Save a **Calendar** draft. Use **Hosts & delivery** on the Dashboard to assign staff and spot overlapping shifts. | Check **Activity centre** for running tasks. Use **Auto Closer** to protect rooms opened by people on your whitelist. | Select a room in **Instance history**. Open **Timeline** to compare staff visits, player joins and Auto Closer decisions. |

<table>
<tr>
<td width="50%" valign="top">
<strong>Who hosted?</strong><br><br>
<a href="docs/images/staff-activity.png"><img src="docs/images/staff-activity.png" alt="Staff attendance with observed time, hosting time and room hours" width="100%"></a>
<br>Choose staff roles or individuals. Compare time observed in the room with time spent there as its opener.
</td>
<td width="50%" valign="top">
<strong>Which room was it?</strong><br><br>
<a href="docs/images/instance-history.png"><img src="docs/images/instance-history.png" alt="Instance history with opener, dates, local joins, Timeline and Quick reopen" width="100%"></a>
<br>Find the world by name, opener or player. <strong>Quick reopen</strong> prepares a new instance for review. You decide when to open it.
</td>
</tr>
</table>

## Moderate your group

<table>
<tr>
<td width="50%" valign="top">
<strong>Review applications</strong><br><br>
<a href="docs/images/join-requests.png"><img src="docs/images/join-requests.png" alt="Join requests with applicant details, badge evidence and selection controls" width="100%"></a>
<br>Review badge evidence before approving a request. Open <strong>Action history → Join history</strong> to check the outcome of a previous decision.
</td>
<td width="50%" valign="top">
<strong>Trace a change</strong><br><br>
<a href="docs/images/audit-logs.png"><img src="docs/images/audit-logs.png" alt="Colour-coded audit entries for a join, role change, instance opening and departure" width="100%"></a>
<br>Filter <strong>Audit logs</strong> by person, date or event. Route selected events to separate Discord channels using webhooks.
</td>
</tr>
</table>

> [!TIP]
> **Did a role change go through?** If the connection dropped mid-action, open **Activity centre → Pending actions** and verify the current state before trying again. You can record a review note and reopen the reminder later.

<details>
<summary><strong>Members, invites and role recovery</strong></summary>

- **Members** searches the saved roster by name, user ID or role. Refresh it to pick up changes made outside VRCGT.
- **Inviter hub** shares invitation history across sources. Check **Group health** for removal holds. A verified rejoin clears the hold.
- **Security** shows incidents and the roles removed by the monitor. Review the evidence before restoring permissions.
- **Kill Switch → Restore roles** lets you choose a snapshot and tick the people whose roles you want to restore.

</details>

<details>
<summary><strong>Companion and Operations</strong></summary>

Open **Companion** from the title bar to search your library, keep notes on friends, build personal dashboards and review recent room activity. Open **Operations** for member history, staff goals, incident reviews and database recovery.

</details>

## Data and privacy

VRCGT stores group rosters, settings, drafts and invitation history in a local SQLite workspace. The default folder is `%LOCALAPPDATA%\VRCGroupTools\`. Use **Settings** to back up your workspace before moving PCs. Keep backups and exports private.

- **Attendance and player joins** depend on VRChat logs available on this PC. A missing entry does not prove someone was absent.
- **VRChat** handles sign-in, group data and actions. **VRC Search** receives the active group ID when VRCGT requests public group statistics.
- **Discord** receives events or presence details when you enable those integrations. Keep webhook URLs private.
- **GitHub** supplies release information at startup. VRCGT asks before downloading an update.

## Support

[**Join the support Discord**](https://discord.gg/conclavevr) or select **Support** in the app.

For a bug, include your version from **Settings → About VRCGT**, what you expected and what happened. Use **Report a bug** to review the diagnostics and save an encrypted report. Send the file privately to **Pɪxᴇʟ**. Never post raw logs, account details or databases in a public channel.

## Build from source

On Windows, install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) specified in [global.json](global.json). From the repository root, run

```powershell
dotnet build src/VRCGroupTools.csproj -c Release
dotnet run --project tests/UiTests -c Release
```

The UI suite uses sample data. Browse the [test projects](tests) or inspect the [Windows build and release workflow](.github/workflows/build.yml).

---

<p align="center">
  <strong>VRCGT</strong> &nbsp; · &nbsp; By Pɪxᴇʟ &nbsp; · &nbsp; <a href="LICENSE">MIT license</a> &nbsp; · &nbsp; <a href="https://github.com/0xE69/VRCGT/releases">Release history</a><br>
  <sub>Independent community project. VRCGT is unaffiliated with VRChat Inc.</sub>
</p>
