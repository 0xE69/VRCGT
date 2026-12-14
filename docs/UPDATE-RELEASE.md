# Windows builds and auto-update

## Find an update

Open **Settings → About VRCGT → Version** to see the installed assembly version. The fourth component is usually zero. For example, `1.2.5.0` matches the tag `v1.2.5`. Compare it with the [latest stable release](https://github.com/0xE69/VRCGT/releases/latest).

VRCGT checks `0xE69/VRCGT` on startup before sign-in. It considers stable releases with a newer numeric version and a matching Windows x64 ZIP. Drafts, prereleases, source archives and pull request artifacts are excluded. The **Check for updates** link in Settings opens the repository.

When you accept an update, the progress window reports download and verification stages. **Cancel** during download lets startup continue. The download deadline is ten minutes, with a 30-second limit for a stalled response body. The replacement helper starts once verification finishes. It waits for the running app to exit, replaces the executable and launches the new version. An immediate launch failure triggers rollback.

If startup keeps showing the old version, check the release assets, relaunch VRCGT and compare the version again. Download and verification messages are in `%LOCALAPPDATA%\VRCGroupTools\Logs\`. Replacement logs are in `%LOCALAPPDATA%\VRCGroupTools\update-logs\`. The installer on the release page is also available for manual updates.

## Check the bundled .NET version

In the 1.2.7 preview, **Settings → About VRCGT → .NET runtime** shows the runtime actually running the app. The portable EXE contains its own Windows Desktop and .NET Core runtime files. A system-wide runtime update does not replace those files. Rebuild and distribute the application after a [Microsoft servicing release](https://dotnet.microsoft.com/en-us/download/dotnet/11.0).

Use a stable .NET 11 SDK at least as recent as 11.0.101. The build workflow requests the latest 11.0 SDK, audits direct and transitive NuGet dependencies and compares both bundled frameworks with Microsoft's current 11.0 release metadata. A local review without an installer can check the ZIP and EXE with `python installer/verify-package.py --portable-only --require-runtime 11.0.1`. Substitute the current stable patch on future builds. The full release verifier still requires an installer.

The [December 2026 CISA alert](https://www.cisa.gov/news-events/alerts/2026/12/10/critical-vulnerabilities-impacting-aspnet-and-net-framework-require-immediate-patching) covers Windows IIS and .NET Framework updates. Follow [Microsoft's separate patch guidance](https://www.microsoft.com/en-us/msrc/blog/2026/12/customer-guidance-for-the-out-of-band-iis-security-update-cve-2026-105519) for those Windows components.

## Prepare a release

Keep these values aligned. The packaging scripts read the project version.

| Location | 1.2.5 example |
| --- | --- |
| [Project](../src/VRCGroupTools.csproj) | `Version` = `1.2.5`, `AssemblyVersion` and `FileVersion` = `1.2.5.0` |
| [Application](../src/App.xaml.cs) | `App.Version` = `1.2.5`, `App.GitHubRepo` = `0xE69/VRCGT` |
| [Installer](../installer/setup.iss) | `MyAppVersion` = `1.2.5` |
| [Changelog](../CHANGELOG.md) | Entry for `1.2.5` |
| [Updater regression suite](../tests/UpdateTests/Program.cs) | Include the previous stable version in the candidate upgrade cases. |
| GitHub release | `v1.2.5`, pointing at the commit used to build the assets |

### Build and verify locally

Use Windows x64 with the .NET 11 SDK, Python 3 and Inno Setup 6. Run these commands from the checkout root in PowerShell, stopping on any failure. Adjust the compiler path if Inno Setup is installed elsewhere.

```powershell
dotnet build src/VRCGroupTools.csproj -c Release -r win-x64 --self-contained true
dotnet publish src/VRCGroupTools.csproj -c Release -r win-x64 --self-contained true --no-build --no-restore -o src/bin/Publish
$compiler = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
& $compiler installer/setup.iss
python installer/package-update.py
python installer/verify-package.py
python installer/verify-history-release.py release-tests
```

The executable in `src/bin/Publish/` supplies both the installer and portable package. The verifier compares the bundled assembly with the Release DLL, checks WPF and SQLite dependencies, inspects version metadata, and verifies the ZIP contents and hashes. Rebuild and repackage together after changing application inputs. [Verification guide](RELEASE-VERIFICATION.md)

The .NET 11.0.1 Windows build uses [single-file extraction](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file) so WPF can load DirectWriteForwarder from disk. This adds temporary disk usage and SDK warning `NETSDK1244`. Keep extraction enabled until the packaged text test passes without it. After building InstanceInviteTests in Release, run `python installer/verify-history-release.py package-smoke` to test the ZIP separately. The release tests also run this check automatically.

### Release assets

A build of 1.2.5 produces three release assets in `installer/Output/`.

| File | Purpose |
| --- | --- |
| `VRCGroupTools-v1.2.5-win-x64.zip` | Portable installation and auto-update payload |
| `VRCGroupTools-v1.2.5-win-x64.zip.sha256` | SHA-256 digest of the ZIP |
| `VRCGroupTools_Setup_1.2.5.exe` | Windows installer |

Keep exactly one portable ZIP. Its root contains `VRCGroupTools.exe` and `SHA256SUMS.txt`. The 1.1.18 updater selects the first ZIP and executable. The current updater verifies the supplied archive and executable digests and checks the executable file version before replacement. [Legacy updater fixture](../tests/UpdateTests/Fixtures/LegacyUpdateService.cs.txt) · [Release selection](../src/Services/UpdateCatalog.cs) · [Package checks](../src/Services/UpdatePackage.cs)

## GitHub workflow

The [Build and Release workflow](../.github/workflows/build.yml) runs on pull requests, manual dispatch, pushes to `main`, `master` or `release/**`, and `v*` tags. The Windows job builds and verifies the installer, ZIP and checksums, runs the offline suites and uploads the package and UI gallery as separate artifacts.

A push to `main` that increases the project version or a matching `vX.Y.Z` tag push enables publication after the build passes. The workflow checks the tag target, preserves an existing published release and stops on a conflicting draft. It uploads all three files before publishing. Documentation-only changes at the same version do not trigger another stable release.

After publication, confirm that the tag resolves to the build commit and the [latest release](https://github.com/0xE69/VRCGT/releases/latest) lists all three assets. Compare the downloaded ZIP digest with the sidecar and the package manifest. The installed version after relaunch is the final check on that computer.

[Release verification](RELEASE-VERIFICATION.md) · [Version history](../CHANGELOG.md) · [README](../README.md)
