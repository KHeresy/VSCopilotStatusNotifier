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

Open **Tools > Options > Copilot Status > Notifications** in Unified Settings to choose which of the seven Copilot states trigger Windows notifications. By default, **Waiting for an answer**, **Waiting for permission**, and **Failed** are enabled; the other states are disabled. Changes are saved by Visual Studio and applied immediately. Existing values in the removed legacy options page are not migrated; the Unified Settings defaults are used initially. For either foreground or background Visual Studio windows, each selected state submits one notification per transition. Each notification includes the Visual Studio window title to identify its source and contains no conversation content; selecting one activates the Visual Studio instance that sent it, or opens Visual Studio if that instance has already exited. The VSIX bundles a self-contained notification helper and removes its notification registration when the extension unloads.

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

### Test Unified Settings in Exp

Version 0.1.4 uses a Unified Settings `ObjectArray` table as the notification settings source.

1. Close the **Experimental Instance** only. Leave any regular Visual Studio instances open.
2. From Developer PowerShell at the repository root, build the Release VSIX:

   ```powershell
   MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
   ```

3. Install that VSIX into the Exp profile. Adjust `$vsInstall` if Visual Studio is installed in a different edition or location:

   ```powershell
   $vsInstall = "$env:ProgramFiles\Microsoft Visual Studio\18\Enterprise"
   $vsixPath = (Resolve-Path .\bin\Release\vs18_12\CopilotStatus.vsix).Path
   & "$vsInstall\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp $vsixPath
   if ($LASTEXITCODE -ne 0) { throw "VSIX installation failed: $LASTEXITCODE" }
   ```

4. With all Experimental Instances closed, refresh the Exp configuration. This command normally exits without opening the IDE window; wait for it to finish:

   ```powershell
   & "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp /UpdateConfiguration
   ```

5. Start the Exp instance in a separate PowerShell window:

   ```powershell
   & "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp
   ```

6. In **Tools > Options**, open **Copilot Status > Notifications**. Confirm all seven fixed states appear and that notification checkboxes can be changed. Verify that changes are persisted and affect subsequent notifications; rows cannot be added, removed, or renamed.

If the settings category is missing, first check **Extensions > Manage Extensions > Installed** for version 0.1.4 and verify that it is enabled. Exp diagnostics are written to `%APPDATA%\Microsoft\VisualStudio\<Exp instance>\ActivityLog.xml`.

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
