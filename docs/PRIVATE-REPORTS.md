# Private bug reports

Available in the local 1.2.8 preview. No online service or GitHub account is required.

## Send a report to Pɪxᴇʟ

1. Choose **Report a bug** on the sign-in screen, at the bottom of the sidebar or in **Settings → About VRCGT**.
2. Describe the screen, what you did, what you expected and what happened. Keep identifying details, passwords, verification codes and links out of your description.
3. Leave the diagnostics options selected or turn off either one. Choose **Review report**.
4. Check the full text. Choose **Edit report** to change your description or remove an entire diagnostics section. Each edit clears the previous confirmation.
5. Confirm your review and choose **Save encrypted file**. Save to a new filename ending in `.vrcgt-report`. Send just that file to Pɪxᴇʟ in a private message. VRCGT does not post it to a channel or an issue tracker.

![Private bug report editor](images/bug-report.png)

## What is included

Every report contains the reviewed description, app and runtime versions, OS, architecture and preparation time. The description filter masks common credential formats, links, email addresses and identifiers. Read it carefully because free text can still identify someone.

| Option | What the preview shows |
| --- | --- |
| VRCGT diagnostics | Recognized events from VRCGT application, crash, exception and updater logs. Includes timestamps, categories, HTTP codes, recognized failures and application stack frames. Free-form log messages and file paths are omitted. |
| Configuration | App and group switches, numeric options, limits, selected-group indicator and recognized theme and update preferences. Groups are unnamed. |

The collector skips database files, login sessions, webhook addresses, roster data, external invite lists and the VRChat client's output logs. The file only contains the preview document. No raw files are attached.

To keep reports manageable, VRCGT reads up to 128 log files, 2 MiB per file and 64 MiB in total. It keeps the last 140 recognized records per file and indicates when earlier entries were omitted. The encrypted document limit is 4 MiB. If you see missing diagnostics, mention the approximate time of the issue.

## Open an incoming report

On the Windows account holding the matching private key, choose **Report a bug → Open report…** and select the incoming file. The app verifies and decrypts it into a read-only text view. Treat the sender and contents as unverified. Anyone with the public app can create a new report.

**Keep the original Windows profile.** The owner key is a non-exportable Windows CNG key. A VRCGT database backup, portable EXE or copy of the repository cannot recover it. If this profile or its key is lost, previous reports can become unreadable. Protect access to the account since processes running under it can use the key.

### Maintainer notes

The app embeds only the public key in `src/Services/ReportRecipient.spki`. The one-time owner provisioning script `installer/initialize-report-key.ps1` verifies the existing key and refuses to substitute a different one. Neither CI nor the distributed app generates the recipient key.

Each file uses a fresh 256-bit AES-GCM key, a random 96-bit nonce and a 128-bit authentication tag. The recipient's RSA-3072 public key wraps the AES key using OAEP with SHA-256. The header, recipient fingerprint and wrapped key are authenticated. Tampering or using the wrong key fails before displaying content.

[README](../README.md) · [Release checks](RELEASE-VERIFICATION.md)
