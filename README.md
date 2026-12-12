# VRCGT · VRChat Group Tools

VRCGT is a Windows desktop app for VRChat group owners and moderators. Switch between managed groups, review membership and audit activity, handle join requests, and prepare posts and events from one workspace.

[![Latest release](https://img.shields.io/github/v/release/0xE69/VRCGT?label=Latest%20release)](https://github.com/0xE69/VRCGT/releases/latest) [![Windows build](https://img.shields.io/github/actions/workflow/status/0xE69/VRCGT/build.yml?branch=main&label=Windows%20build)](https://github.com/0xE69/VRCGT/actions/workflows/build.yml) [![MIT license](https://img.shields.io/badge/License-MIT-green)](LICENSE)

**[Download for Windows x64](https://github.com/0xE69/VRCGT/releases/latest)** · [What changed](CHANGELOG.md) · [Discord support](http://discord.gg/conclavevr) · [Report an issue](https://github.com/0xE69/VRCGT/issues)

## Install and sign in

1. On Windows 10 or 11, run the **Setup** installer. For a portable copy, extract the **win-x64** ZIP and run `VRCGroupTools.exe`. Both builds include the .NET 8 runtime.
2. Sign in with your VRChat account. If prompted, select an available verification method and enter your email, authenticator or recovery code.
3. Choose an **Active group** in the sidebar. To add one, open **Manage groups → Add group** and enter its full `grp_…` ID. Check the selected group before taking an action. VRChat permissions determine which actions can succeed.

VRCGT checks GitHub for stable updates at startup. **Settings → About VRCGT → Version** shows your installed build. A version ending in `.0` such as `1.2.2.0` corresponds to release `1.2.2`. The [latest release page](https://github.com/0xE69/VRCGT/releases/latest) shows what the updater can offer.

## Where is the membership graph?

In **VRCGT 1.2.2 and later**, open **Community → Group info** and scroll below **About this group** and **Group details** to **Member history**. If the latest release still shows **1.2.1**, the graph is available only in the 1.2.2 preview. [Track the 1.2.2 patch](https://github.com/0xE69/VRCGT/pull/38)

![Member history card showing the membership trend, four statistics, scan date and Refresh statistics button](docs/images/member-history.png)

*Example from [CONCLAVE on VRC Search](https://search.vrcwwt.com/groups/grp_cefa3765-a0c9-4901-847f-8471b63dd9e4/), scanned 11 December 2026.*

| I want to update | Where to go | What happens |
| --- | --- | --- |
| The group name, icon or current counts | **Group info → Refresh** | Fetches the selected group's profile from VRChat. |
| The graph, online count, public posts or 90-day growth | **Member history → Refresh statistics** | Requests the latest public scan from VRC Search. The app normally reuses a saved scan for 12 hours. |
| The list of people and their roles | **Members → Refresh** | Downloads the roster from VRChat. The previous SQLite copy stays available if the download stops early. |

Opening **Members** reuses the saved roster. Successful role changes, kicks and bans made there update that copy. For changes made elsewhere, use **Refresh**. [How group data and caching work](MANAGED-GROUP-REFRESH.md)

## Find a tool

| Sidebar section | Tools |
| --- | --- |
| **Community** | **Group info**, **Group posts**, **Join requests**, **Members**, **User search**, **Bans** and **Member backup**. Review requests, manage roles and compare saved rosters. [Membership and moderation](USER-SEARCH-MODERATION.md) |
| **Invitations** | **Inviter hub** includes Group, Instances, Friends, Game log and Bulk inviter. **Badge scanner** separates verified, unverified and unknown results. [Invitation sources and shared history](docs/AUTO-INVITE.md) |
| **Operations** | **Calendar events** saves drafts and opens a review for each publication. **Instance creator** builds launch links. **Audit logs** filters and exports activity. [Posts and events](docs/PUBLICATION-SETUP.md) |
| **Workspace** | **Discord** routes audit notifications. **Security** manages thresholds and trusted users. **Auto closer** checks age gate, region and access rules. **Kill switch** reviews role removal and saved role snapshots. [Discord and audit guide](docs/DISCORD-AND-AUDIT.md) |

Open **Settings** in the title bar for theme, interface scale, language, region, startup and tray options.

## Send audit notifications to Discord

1. In Discord, open **Server Settings → Integrations → Webhooks**. Create or select a webhook for the destination channel and copy its URL.
2. In VRCGT, choose the group and open **Discord → Webhook setup** in 1.2.2. Paste the URL into **Discord webhook URL** beside the category you want, such as **Member events**.
3. Tick the events, choose **Save webhooks** and check the status above the categories. In **Audit logs**, check that **Auto-refresh** is on.

Look for green **+** joins and amber **−** leaves in the 1.2.2 audit view. The event description and type appear alongside each marker. [Screenshots, event routing and troubleshooting](docs/DISCORD-AND-AUDIT.md)

## Local data and connections

VRCGT stores group settings, SQLite data, drafts and logs under `%LOCALAPPDATA%\VRCGroupTools\`. The main database, `vrcgrouptools.db`, includes cached rosters and shared invitation history. Keep this folder private. Settings can contain webhook URLs, and logs and exports can include user or group information.

VRCGT contacts VRChat for account and group operations and GitHub for updates. Starting in 1.2.2, it requests public statistics from VRC Search using the active group ID. Configured Discord integrations can send notifications, approved announcements or presence details. [Group data sources](MANAGED-GROUP-REFRESH.md) · [Discord destinations](docs/DISCORD-AND-AUDIT.md)

## Build and contribute

From the repository root on Windows with the .NET 8 SDK, build the app and run the offline interface checks.

```powershell
dotnet build src/VRCGroupTools.csproj -c Release
dotnet run --project tests/UiTests -c Release
```

Open `installer/Output/ui-review/index.html` to inspect the generated screens. For a contribution, describe the affected workflow and include the checks you ran. [Interface review](docs/INTERFACE-REDESIGN.md) · [Test suites](docs/RELEASE-VERIFICATION.md) · [Packaging and updates](docs/UPDATE-RELEASE.md)

## Support and license

In 1.2.2, use **Support** in the sign-in window, sidebar footer or **Settings → About VRCGT**. For a bug report, include the installed version, the screen and the steps that reproduced the problem. Redact account details, tokens and webhook URLs. [Join the support Discord](http://discord.gg/conclavevr)

Created by **Pɪxᴇʟ** with contributions from the community. VRCGT is an independent community project unaffiliated with VRChat Inc. [MIT license](LICENSE)
