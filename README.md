# Copilot Status Notifier for Visual Studio

Copilot Status Notifier for Visual Studio is a Visual Studio extension (VSIX) that monitors the **GitHub Copilot** Output pane and reflects recognized Copilot activity on the Visual Studio taskbar button. It uses a taskbar overlay and Windows notifications to call attention to background waits or failures.

## Features

| Copilot state | Taskbar overlay | Taskbar flashing |
|---|---|---|
| Working | Busy icon | None |
| Waiting for an answer | Question icon | Continuous while Visual Studio is in the background; stops when it returns to the foreground or the wait ends |
| Waiting for permission | Approval icon | Continuous while Visual Studio is in the background; stops when it returns to the foreground or the wait ends |
| Succeeded / Cancelled | Completion icon | None |
| Failed | Warning icon | Three flashes when Visual Studio is in the background |
| Idle | Cleared | None |

For either foreground or background Visual Studio windows, a Windows notification is submitted once per transition to **Waiting for an answer**, **Waiting for permission**, or **Failed**. Each notification includes the Visual Studio window title to identify its source and contains no conversation content; selecting one activates the Visual Studio instance that sent it, or opens Visual Studio if that instance has already exited. Success and cancellation are not notified. The VSIX bundles a self-contained notification helper and removes its notification registration when the extension unloads.

Foreground terminal states are shown briefly (about one second); background terminal states remain until Visual Studio returns to the foreground. The extension also adds a **Copilot Status** pane to Visual Studio's Output window for diagnostics.

## Requirements

- Windows 10 or later, with notifications enabled for the application
- Visual Studio 2026, version 18.12 or later
- GitHub Copilot extension and its **GitHub Copilot** Output pane
- Visual Studio SDK/MSBuild to build from source

## Install

Install the generated VSIX with the Visual Studio Installer for extensions:

```text
bin\Release\vs18_12\CopilotStatus.vsix
```

The extension starts automatically in Visual Studio. To inspect its diagnostics, open **View > Output** and select **Copilot Status**.

## Build and test

From a Visual Studio Developer PowerShell with the Visual Studio SDK installed, build the solution:

```powershell
MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
```

Run the unit tests:

```powershell
vstest.console.exe .\tests\CopilotStatus.Tests\bin\Release\net48\CopilotStatus.Tests.dll
```

The build produces the VSIX at `bin\Release\vs18_12\CopilotStatus.vsix`.

## How it works

1. The extension reads newly appended text from the GitHub Copilot Output pane; it does not switch the selected Output pane.
2. It recognizes observed Copilot lifecycle and wait events and tracks sessions and related tool calls.
3. It updates the Visual Studio taskbar overlay and, when appropriate, requests taskbar-button flashing through the Windows API.

The Copilot Output event format is not a documented stable public API. Event parsing may need to be updated if Visual Studio or GitHub Copilot changes the format. When the source is unavailable or reset, the extension clears its tracked state rather than inferring success from silence.

## Privacy and limitations

The extension monitors local Visual Studio Output and does not intentionally store or log prompts, answers, tool arguments, or raw Output lines. Its diagnostic pane records event types, activity changes, short correlation identifiers, and taskbar requests or errors.

Taskbar overlays and flashing are subject to Windows taskbar behavior and may be less predictable when multiple Visual Studio windows are grouped. The current implementation and unit tests cover flashing policy; the latest flashing build has not yet been confirmed in a hands-on Experimental Instance test. See [status.md](status.md) for current validation status and [CopilotStatus.md](CopilotStatus.md) for design details.
