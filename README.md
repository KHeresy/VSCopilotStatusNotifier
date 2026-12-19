# Copilot Status Notifier for Visual Studio

Copilot Status Notifier for Visual Studio is a Visual Studio extension (VSIX) that monitors output from **GitHub Copilot** and displays recognized Copilot activity on the Visual Studio taskbar button. Activity is shown through a taskbar overlay; when Copilot is waiting for user input in the background or has failed, the extension also uses taskbar flashing and Windows notifications. Each notification channel can be enabled or disabled per Copilot state for foreground and background in the extension options.

## Features

### Default notifications

The defaults match the tables in **Tools > Options > Copilot Status Notifier**. Values in the table are shown as **Foreground / Background**.

| Copilot state | Taskbar icon | Taskbar flash | System notification |
|---|---|---|---|
| Working | Yes / Yes | No / No | No / No |
| Waiting for an answer | Yes / Yes | Yes / Yes | No / Yes |
| Waiting for permission | Yes / Yes | Yes / Yes | No / Yes |
| Succeeded | Yes / Yes | No / No | No / No |
| Cancelled | Yes / Yes | No / No | No / No |
| Failed | Yes / Yes | No / Yes | Yes / Yes |

Taskbar icons: Working shows a busy icon, Waiting for an answer a question mark, Waiting for permission an orange warning triangle with an exclamation mark, Succeeded a green check mark, Cancelled a gray horizontal line, and Failed a red circular exclamation mark; Idle clears the overlay.
Taskbar flash: continuous while waiting for an answer or permission, three flashes for other enabled states.
Foreground terminal states are shown briefly (about one second); background terminal states remain until Visual Studio returns to the foreground.

The extension also adds a **Copilot Status Notifier** pane to Visual Studio's Output window for diagnostics.

### Notification settings

Open **Tools > Options > Copilot Status Notifier** to configure notifications. Two tables control what happens while Visual Studio is in the foreground and in the background:

- **Foreground notifications**
- **Background notifications**

Each table has one row per configurable Copilot state (Working, Waiting for an answer, Waiting for permission, Succeeded, Cancelled, Failed) with three channels. The Idle state (no active Copilot session) is not listed; it always clears the taskbar overlay and never flashes or shows a notification.

| Column | Effect |
|---|---|
| Taskbar icon | Shows the state's overlay icon on the Visual Studio taskbar button |
| Taskbar flash | Flashes the taskbar button and window title bar: continuous while waiting for an answer or permission, three flashes for other enabled states |
| System notification | Shows a Windows toast notification |

Rows cannot be added, removed, or renamed. Changes take effect without restarting Visual Studio. The defaults match the table in [Default notifications](#default-notifications).

### Diagnostic logging

Open **Tools > Options > Copilot Status Notifier** and toggle **Debug information** (at the bottom of the page). The setting is off by default and takes effect without restarting Visual Studio.

- **Off:** records concise monitor/source status, activity changes, notification results, and errors.
- **On:** also records parsed event types, effective notification settings and decisions, taskbar API requests, toast-helper launch details, target PID/HWND, assembly context, and full exception details.

## Requirements

- Windows 10 or later, with notifications enabled for the application
- Visual Studio 2026, version 18.12 or later
- GitHub Copilot extension and its **GitHub Copilot** Output pane
- Visual Studio SDK/MSBuild to build from source

## How it works

1. The extension incrementally reads newly appended text from the GitHub Copilot Output pane without changing the currently selected Output pane.
2. It recognizes observed Copilot lifecycle and wait events and tracks sessions and related tool calls.
3. It updates the Visual Studio taskbar overlay and, when appropriate, requests taskbar-button and title-bar flashing through the Windows API.

The Copilot Output event format is not a documented, stable public API. Event parsing may need to be updated if Visual Studio or GitHub Copilot changes the format. When the source is unavailable or reset, the extension clears its tracked state rather than inferring success from silence.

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

## Install

Install the generated VSIX with the Visual Studio Installer for extensions:

```text
CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix
```

The extension starts automatically in Visual Studio. To view diagnostics, open **View > Output** and select **Copilot Status Notifier**.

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

## Privacy and limitations

The extension monitors local Visual Studio Output and does not intentionally store or log prompts, answers, tool arguments, or raw Output lines, including when **Debug information** is enabled. Detailed diagnostics record event types, shortened correlation identifiers, settings and notification decisions, taskbar requests, process/window identifiers, and errors.

Taskbar overlays and flashing are subject to Windows taskbar behavior and may be less predictable when multiple Visual Studio windows are grouped. The current implementation and unit tests cover flashing policy; the latest flashing build has not yet been confirmed in a hands-on Experimental Instance test. See [CopilotStatusNotifier.md](CopilotStatusNotifier/CopilotStatusNotifier.md) for design details and validation status, and [TODO.md](TODO.md) for outstanding verification items.
