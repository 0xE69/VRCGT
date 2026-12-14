# Current-instance invitation tests

Run the harness from the repository root on Windows with the .NET 11 SDK.

```powershell
dotnet run --project tests/InstanceInviteTests -c Release
```

The suite exercises **Friends → Invite to Current Instance** using synthetic logs, simulated HTTP responses and the application's generated commands. A nonzero exit code indicates a failed check.

## Test coverage

- **Session detection** requires a single running client, a fresh log associated with that session and a completed join. The suite checks supported join markers, room transitions, stale data, log rotation and disconnects.
- **Recipient review** covers selected friends, duplicate entries, empty selections, confirmation and cancellation.
- **Dispatch** rechecks the acting account and destination after waiting. Changes stop the remaining batch. An in-flight request may still complete.
- **Outcomes** distinguish accepted, failed, uncertain and unsent requests. Transport loss leaves the result uncertain.
- **WPF integration** exercises the compiled Friends view and service registrations with test dependencies. Keep this check last because WPF allows a single application instance per process. The harness uses a plain WPF application to isolate production startup.

## Packaged WPF startup check

After [building the Windows package](../../docs/UPDATE-RELEASE.md#build-and-verify-locally) and the test project, the following Git Bash command loads the published app host with a test-only startup hook. Run it from the repository root.

```bash
DOTNET_STARTUP_HOOKS="$(cygpath -m "$PWD")/tests/InstanceInviteTests/bin/Release/net11.0-windows/win-x64/InstanceInviteTests.dll" VRCGT_ARTIFACT_SMOKE=1 ./src/bin/Publish/VRCGroupTools.exe
```

The expected marker is `ARTIFACT_SMOKE_PASS`. The hook loads the packaged application resources and verifies that WPF draws visible text offscreen. It exits before normal startup. The release runner also checks a fresh copy from the ZIP. Run just that check with `python installer/verify-history-release.py package-smoke`. The offline suite uses synthetic session data and simulated delivery.

[Inviter hub](../../docs/AUTO-INVITE.md) · [Release verification](../../docs/RELEASE-VERIFICATION.md)
