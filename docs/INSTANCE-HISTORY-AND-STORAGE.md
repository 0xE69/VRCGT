# Instance history and database backups

**Available from version 1.2.8**

Close earlier copies of VRCGT before starting this build. Its first launch upgrades the local workspace. The pictures below use fictional groups and people.

## Find an instance

Open **Instance history** next to **Instance creator**. Search by world name, world ID, room number, opener, player name or user ID. Select a state to narrow the list. Select a room to see world details and the recorded joins, newest first. Times use your computer's local time.

![History list and observed player joins](images/instance-history.png)

| Field | Evidence |
| --- | --- |
| Opened by | The actor on the VRChat group instance creation event. Hover for the ID. The person who closed a room can be different. |
| Opened on | The creation audit timestamp or a creation time supplied in the live listing. |
| Closed on | A matching closure or deletion event. Leaving VRChat or losing sight of a room does not establish its closing time. |
| State | **Open** requires the current group listing. **Closed** requires a recorded closure. **Unknown** means the evidence is incomplete. |
| World | VRCGT looks up world details by ID and caches successful results. Select a row to prioritize its lookup. An unavailable thumbnail shows a globe. |
| Player joins | Confirmed group rooms from this computer's VRChat output logs. Rejoins at different times get separate rows. A name-only event cannot establish a user ID. |

Opening the page checks local files, saved audit data and the current group listing. **Refresh** also requests the latest 100 openings and 100 closures when audit permissions allow. For older events, use **Audit logs → Fetch history**, then refresh this page. These lookups do not start the audit monitor.

VRCGT can only show player joins observed by this computer. A first scan cannot recover files VRChat has already deleted. Repeated scans merge previously recorded visits, including visits from files that have since rotated out. The history stores names, available IDs, times and a room key with hashed location modifiers. The separate audit cache may include full audit records.

## Quick reopen

Select a closed or unconfirmed room and choose **Quick reopen**. This prepares a draft in **Instance creator**. Check the world, group access, age gate, region and queue. Some details may be unavailable, so review the defaults before creating a link. The old instance ID, roster and scheduled time stay behind. An open room has no reopen action.

## Back up or move the workspace

![Settings and database actions](images/database-settings.png)

The default file is `%LOCALAPPDATA%\VRCGroupTools\vrcgrouptools.db`. Hover over its name in **Settings → Database & backups** to see the active path.

- **Back up now** saves a timestamped snapshot in the `Backups` folder beside the active database.
- **Export copy** saves a snapshot to a new file of your choice. Both actions use SQLite's online backup API and check the result before reporting success. Existing files are preserved.
- **Check integrity** runs SQLite's quick check and checks the VRCGT schema marker, required tables and document formats.
- **Use another database** selects a trusted, writable VRCGT copy. The app backs up the current database and changes files on the next launch. **Cancel switch** keeps the current file.

To migrate, pause active work and save edits. Export a new copy to the destination, select it with **Use another database**, and restart promptly. Confirm the filename, run **Check integrity** and review group settings before resuming work. If restoring an older backup, duplicate the backup first and select the duplicate as the working file. The selected file becomes writable. Later changes to the original are never merged, and an older snapshot may omit recent invitation or publication outcomes.

If the selected drive is missing, VRCGT stops startup. Reconnect it or close VRCGT and rename `%LOCALAPPDATA%\VRCGroupTools\database.location` to return to the default file. Keep the original database available until the move has been checked.

## What travels with the database

The first upgrade backs up an existing main database before schema changes. It imports settings, group configuration, calendar events, templates, automation rules, pending posts, announcement configuration and delivery records, and publication attempts in one transaction. A failed import preserves the source files. A successful import is marked so later launches skip old files. Legacy copies remain on disk and may still contain sensitive data.

The workspace includes the existing member and audit caches, moderation and security records, invitation history, saved sessions, staff data and instance history. Treat every copy as private. Webhooks and personal records can be readable. Windows-protected credentials may require signing in or entering a destination again on a different Windows profile.

VRChat's own logs, external SQLite lists selected in Bulk Inviter, diagnostic logs, backup files and the small location pointer stay separate. Reconnect external inputs after a move. Avoid copying a running SQLite file directly because recent changes may still be in its write-ahead log.

[Roadmap](ROADMAP.md) · [README](../README.md)
