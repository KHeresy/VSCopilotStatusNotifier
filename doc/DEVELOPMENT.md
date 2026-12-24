# Development

[English](DEVELOPMENT.md) | [繁體中文](DEVELOPMENT_TW.md)

Build, test, debugging, and Experimental Instance instructions for Copilot Status Notifier for Visual Studio. For installation and usage, see [README.md](../README.md).

## Prerequisites

- Windows 10 or later
- Visual Studio 2026, version 18.12 or later
- Visual Studio SDK/MSBuild
- GitHub Copilot extension and its **GitHub Copilot** Output pane (for manual testing)

## Build and test

From a Visual Studio Developer PowerShell with the Visual Studio SDK installed, build the solution:

```powershell
MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
```

Run the unit tests:

```powershell
vstest.console.exe .\tests\CopilotStatusNotifier.Tests\bin\Release\net48\CopilotStatusNotifier.Tests.dll
```

The build produces the VSIX at `CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix`.

The GitHub Actions workflow at `.github/workflows/build.yml` builds and tests the solution on pushes and pull requests. It also supports manual runs and uploads the VSIX as a workflow artifact. Pushing a tag in the exact `vMAJOR.MINOR.PATCH` format (for example, `v1.2.3`) sets the VSIX version from the tag and creates a draft GitHub Release with the VSIX attached after the build and tests pass. Review the draft and publish it when ready; only then does the workflow publish that release asset to the Visual Studio Marketplace using GitHub OIDC trusted publishing. Configure the `Heresy` publisher's trusted publishing policy to authorize this repository and `.github/workflows/build.yml`; no Marketplace PAT secret is needed. Use a new version for each release.

## NuGet packages and VSIX assembly versions

> **Maintenance rule: do not update NuGet packages, and do not use "Update all NuGet packages".** The current versions must remain aligned with Visual Studio 18.12/VSSDK assembly binding; an arbitrary upgrade can make the VSIX fail to load assemblies at runtime.

The main VSIX project previously referenced `System.Text.Json 11.0.1` directly, causing its assembly reference to require `System.Text.Json, Version=11.0.0.1`. The `devenv.exe.config` in VS 18.12 only redirects `0.0.0.0-10.0.0.14` to the built-in `10.0.0.14`, so parsing `debugger_wait` JSON threw `FileNotFoundException`.

The current fix and constraints are:

- Do not add a direct `System.Text.Json` `PackageReference` to the main VSIX project; let `Microsoft.VisualStudio.Sdk` resolve the compatible version (currently `10.0.10`).
- Keep the test project on `System.Text.Json 10.0.10`, matching the VSIX compile-time reference; do not upgrade it independently.
- Do not privately deploy the main extension's `System.Text.Json.dll` in the VSIX, modify `devenv.exe.config`, or hardcode `10.0.0.14`.
- `Notifications/System.Text.Json.dll` inside the VSIX belongs to the self-contained ToastHelper and is expected; it is not a private assembly for the main extension.

If packages must be updated in the future, first confirm the versions and binding redirects supported by the new VSSDK/VS release, update the main project, tests, and documentation together, and verify the `debugger_wait` `WaitUI` flow in an Experimental Instance. Never update only one project.

## Project layout

- `CopilotStatusNotifier/` — main VSIX project
  - `Hosting/` — package, controller, logging, and settings integration
  - `Monitoring/` — output monitoring, event parsing, history import, and source health
  - `State/` — event/state core contracts, attribution, phase tracking, and state machine
  - `Notifications/` — notification policy, coordination, dispatch, and toast integration
  - `Shell/` — taskbar, overlay, native Windows, and Visual Studio window integration
- `CopilotStatusNotifierToastHelper/` — Windows toast notification helper
- `Deployment/` — Visual Studio Marketplace publish manifest and overview
- `tests/CopilotStatusNotifier.Tests/` — unit tests
- `CopilotStatusNotifier/CopilotStatusNotifier.md` — design details and validation status
- `TODO.md` — outstanding verification items

The project files explicitly list their `Compile` items (`EnableDefaultItems` is disabled). When adding a `.cs` file, add it to the corresponding `.csproj` as well; SDK-style projects do not support `.csproj.filters`. Source folders organize the physical files only; all existing classes retain the `CopilotStatusNotifier` namespace.

## Architecture

```text
GitHub Copilot Output pane
        │
        ▼
RawLineReader ── offset / sequence / timestamp / sourceId
        │
        ▼
PhaseTracker ── Live / Replay(scope=session) / Reload
        │
        ▼
EventParserV2 ── eventId / parentId / sessionId? / kind / payload / origin
        │
        ▼
AttributionResolver ◄── EventIndex (eventId, parentId, toolCallId, requestId)
        │
        ├── LiveRouter ──► SessionReducer (one per session)
        │                        │
        │                        ▼
        │                  SessionRegistry
        │                        │
        │              ┌─────────┴─────────┐
        │              ▼                   ▼
        │       SnapshotProjector   NotificationCoordinator
        │              │                   │
        │              ▼                   ▼
        │       Overlay / Flash        Toast
        │
        └── HistoryImporter (replay events build history only; no notifications)
```

The architecture keeps event parsing, session attribution, state reduction, and presentation separate; the implementation is split across `CopilotEventParser`, `CopilotEventPhaseTracker`, `CopilotAttributionResolver`/`CopilotEventIndex`, `CopilotStateMachine`, `CopilotHistoryImporter`, and `CopilotStatusNotifierController`. `CopilotNotificationPolicy` and `CopilotToastCoordinator` produce notification plans, and `CopilotNotificationCoordinator` dispatches them through `ICopilotNotificationDispatcher` to the existing Overlay, Flash, and Toast platform controllers; tests can substitute a fake dispatcher for Visual Studio/Windows components. Events are attributed to sessions using explicit session IDs, tool/request mappings, and the `parentId` event chain; unattributed events are quarantined and reported diagnostically instead of being guessed. Replay events build history only and do not affect live state or notifications; a rewind resets the rewound session.

P2 adds an explicit State Core boundary with `CopilotStateCoreEvent`, `CopilotStateCoreTick`, `CopilotStateCoreTransition`, and `ICopilotStateCore`. `CopilotStateCoreAdapter` wraps the existing `CopilotStateMachine`; the controller consumes its snapshots and ordered diagnostic/terminal outputs, then publishes those outputs outside state reduction. Notification dispatch remains in the P1 coordinator, and the core contracts have no notification or VS SDK dependency. `CopilotStateCoreParityTests` compares legacy and adapter results with a fixed clock across replay, quarantine, waits, multi-session terminal transitions, timeout, reset, and session reuse.

P3 encapsulates the Output source in `CopilotOutputSourceAdapter`, with `CopilotSourceCoordinator` managing Start/Stop/Poll, Primary/Shadow routing, and generations. The coordinator validates the generation before events enter the State Core; stale-generation and Shadow events cannot update the authoritative state, and source status follows the same route. Reset/unavailable clears the projection without fabricating a terminal outcome, while reconnect starts at the current Output tail to avoid replaying backlog. The controller handles only the current Primary's transitions/status, and notification policy and dispatch remain in the notification layer. On unload, the adapter unsubscribes from the monitor and releases the State Core. Shadow currently provides only the isolation contract; no alternative source or difference comparison is connected yet.

Multi-session presentation uses one aggregate state instead of cycling icons between sessions: with any active session, the taskbar shows Waiting for permission > Waiting for an answer > Waiting for user action > Working; with only terminal sessions, it shows Failed > Cancelled > Succeeded. Terminal toasts are emitted per session so the aggregate priority cannot hide another session's result.

## Debugging and diagnostics

The extension adds a **Copilot Status Notifier** pane to Visual Studio's Output window for diagnostics.

Open **Tools > Options > Copilot Status Notifier** and toggle **Debug information** (at the bottom of the page). The setting is off by default and takes effect without restarting Visual Studio.

- **Off:** records concise monitor/source status, activity changes, notification results, and errors.
- **On:** also records parsed event types, effective notification settings and decisions, taskbar API requests, toast-helper launch details, target PID/HWND, assembly context, and full exception details.

The Copilot Output event format is not a documented, stable public API. Event parsing may need to be updated if Visual Studio or GitHub Copilot changes the format. When the source is unavailable or reset, the extension clears its tracked state rather than inferring success from silence.

## Test in a Visual Studio Experimental Instance

Visual Studio can create an isolated test environment using `/RootSuffix`. For details, see the [official documentation](https://learn.microsoft.com/en-us/visualstudio/extensibility/the-experimental-instance).

### Install in the Experimental Instance

The following example uses `vswhere` to locate Visual Studio 18 automatically and install the VSIX into the `Exp` experimental profile. If multiple Visual Studio 18 editions are installed, `-latest` selects the latest one; you can also set `$vsInstall` manually. Close all Exp instances before proceeding; regular Visual Studio instances can remain open.

```powershell
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsInstall = & $vswhere -latest -products * -version "[18.0,19.0)" -requires Microsoft.Component.MSBuild -property installationPath
$vsixPath = (Resolve-Path .\CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix).Path
```

If this extension is already installed in Exp, uninstall it first:

```powershell
& "$vsInstall\Common7\IDE\VSIXInstaller.exe" /uninstall:Heresy.CopilotStatusNotifier /rootSuffix:Exp
```

Then install the VSIX:

```powershell
& "$vsInstall\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp $vsixPath
```

### Start the Experimental Instance

```powershell
& "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp /UpdateConfiguration
& "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp
```

If the ActivityLog shows an old DLL path or `CreateInstance failed` after reinstalling the VSIX, close all Exp instances and run `devenv.exe /RootSuffix Exp /UpdateConfiguration` before starting Exp again. The Exp ActivityLog is at `%APPDATA%\Microsoft\VisualStudio\18.0_<build>Exp\ActivityLog.xml` and installed extensions are under `%LOCALAPPDATA%\Microsoft\VisualStudio\18.0_<build>Exp\Extensions\`.

## Validation notes

Taskbar overlays and flashing are subject to Windows taskbar behavior and may be less predictable when multiple Visual Studio windows are grouped. The current implementation and unit tests cover flashing policy; the latest flashing build has not yet been confirmed in a hands-on Experimental Instance test.

See [CopilotStatusNotifier.md](../CopilotStatusNotifier/CopilotStatusNotifier.md) for design details and [TODO.md](../TODO.md) for outstanding verification items, including overlapping-session behavior.
