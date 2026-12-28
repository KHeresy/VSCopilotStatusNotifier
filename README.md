<p align="center">
  <a href="https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier">
    <img src="CopilotStatusNotifier/Assets/CopilotStatusNotifier.png" alt="Copilot Status Notifier icon" width="128">
  </a>
</p>

# Copilot Status Notifier for Visual Studio

[繁體中文](README_TW.md)

[![Visual Studio Marketplace](https://vsmarketplacebadges.dev/version/Heresy.CopilotStatusNotifier.svg)](https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier)

Copilot Status Notifier for Visual Studio is a Visual Studio extension (VSIX) that monitors the **GitHub Copilot** Output pane to recognize Copilot activity. Based on the user's settings, it notifies them by updating the taskbar button icon or sending Windows notifications, making it easier to multitask.

Notification behavior for each state can be configured separately for when Visual Studio is in the foreground or background.

## Features

### Status icons

Each Copilot state shows a different badge on the Visual Studio taskbar icon:

| Working | Waiting for an answer | Waiting for permission | Waiting for user action | Succeeded | Cancelled | Failed |
|---|---|---|---|---|---|---|
| ![Working](doc/images/busy.png) | ![Waiting for an answer](doc/images/ask.png) | ![Waiting for permission](doc/images/request.png) | ![Waiting for user action](doc/images/action.png) | ![Succeeded](doc/images/successeded.png) | ![Cancelled](doc/images/canceled.png) | ![Failed](doc/images/error.png) |

### Default notifications

The defaults match the tables in **Tools > Options > Copilot Status Notifier**. Values in the table are shown as **Foreground / Background**.

| Copilot state | Taskbar icon | Taskbar flash | System notification |
|---|---|---|---|
| Working | Yes / Yes | No / No | No / No |
| Waiting for an answer | Yes / Yes | Yes / Yes | No / Yes |
| Waiting for permission | Yes / Yes | Yes / Yes | No / Yes |
| Waiting for user action | Yes / Yes | Yes / Yes | No / Yes |
| Succeeded | Yes / Yes | No / No | No / No |
| Cancelled | Yes / Yes | No / No | No / No |
| Failed | Yes / Yes | No / Yes | Yes / Yes |

Notes:
- Taskbar icons: Working shows a busy icon, Waiting for an answer a question mark, Waiting for permission a yellow warning triangle with an exclamation mark, Waiting for user action a teal mouse pointer, Succeeded a green check mark, Cancelled a gray horizontal line, and Failed a red circular exclamation mark; Idle clears the icon.
- Waiting for user action is triggered by a `debugger_wait` tool call with `waitMode=WaitUI`; it is distinct from a question that needs an answer.
- Taskbar flash: continuous while waiting for an answer, permission, or user action, three flashes for other enabled states.

Foreground terminal states are shown briefly (about one second); background terminal states remain until Visual Studio returns to the foreground.

The extension also adds a **Copilot Status Notifier** pane to Visual Studio's Output window for diagnostics.

### Notification settings

Open **Tools > Options > Copilot Status Notifier** to configure notifications. Two tables control what happens while Visual Studio is in the foreground and in the background:

- **Foreground notifications**
- **Background notifications**

Each table has one row per configurable Copilot state (Working, Waiting for an answer, Waiting for permission, Waiting for user action, Succeeded, Cancelled, Failed) with three channels. The Idle state (no active Copilot session) is not listed; it always clears the taskbar icon and never flashes or shows a notification.

| Column | Effect |
|---|---|
| Taskbar icon | Shows the state's icon on the Visual Studio taskbar button |
| Taskbar flash | Flashes the taskbar button and window title bar: continuous while waiting for an answer, permission, or user action, three flashes for other enabled states |
| System notification | Shows a Windows system notification |

Rows cannot be added, removed, or renamed. Changes take effect without restarting Visual Studio. The defaults match the table in [Default notifications](#default-notifications).

### Status source (experimental)

In **Tools > Options > Copilot Status Notifier**, **Primary source (experimental)** selects the authoritative Copilot status source:

- **Output window** (default): Monitors the **GitHub Copilot** Output pane.
- **Harness/MEF (experimental)**: Subscribes to read-only Copilot Harness/MEF backend events. Changes take effect without restarting Visual Studio, and the extension automatically falls back to **Output window** if the Harness/MEF source fails to start or becomes unavailable.

> This mode is experimental and has not yet completed full Visual Studio Experimental Instance verification.

### Diagnostics

The extension writes diagnostics to the **Copilot Status Notifier** Output pane. To enable detailed logging, turn on **Debug information** in the extension options. See [DEVELOPMENT.md](doc/DEVELOPMENT.md#debugging-and-diagnostics) for details.

## Requirements

- Windows 10 or later, with notifications enabled for the application
- Visual Studio 2026, version 18.12 or later
- GitHub Copilot extension and its **GitHub Copilot** Output pane

## How it works

1. The extension incrementally reads newly appended text from the GitHub Copilot Output pane without changing the currently selected Output pane.
2. It recognizes observed Copilot lifecycle and wait events and tracks sessions and related tool calls.
3. It updates the Visual Studio taskbar overlay and, when appropriate, requests taskbar-button and title-bar flashing through the Windows API.

The Copilot Output event format is not a documented, stable public API. Event parsing may need to be updated if Visual Studio or GitHub Copilot changes the format. When using the experimental **Harness/MEF** primary source, the extension subscribes to read-only backend events instead of polling Output; if that source fails to start or becomes unavailable, it falls back to the Output source. When the active source is unavailable or reset, the extension clears its tracked state rather than inferring success from silence.

## Install

Install the extension from the [Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier), or install the generated VSIX with the Visual Studio Installer for extensions:

```text
CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix
```

The extension starts automatically in Visual Studio. To view diagnostics, open **View > Output** and select **Copilot Status Notifier**.

## Development

Build, test, debugging, and Experimental Instance instructions are in [DEVELOPMENT.md](doc/DEVELOPMENT.md).

## Changelog and known issues

- [Changelog](CHANGELOG.md)
- [Known issues](KNOWN_ISSUES.md)

## Privacy and limitations

- The extension monitors local Visual Studio Output (or, when explicitly enabled, read-only Harness/MEF backend events) and does not intentionally store or log prompts, answers, tool arguments, or raw Output lines, including when **Debug information** is enabled. Detailed diagnostics record event types, shortened correlation identifiers, settings and notification decisions, taskbar requests, process/window identifiers, and errors.
- Default state detection relies on lines emitted in the GitHub Copilot Output pane. If Visual Studio or GitHub Copilot changes the output format, the extension may fail to recognize states correctly.
- The optional **Harness/MEF (experimental)** primary source depends on undocumented, internal, experimental Visual Studio Copilot APIs (`Microsoft.VisualStudio.Copilot.Core.dll` and `Microsoft.VisualStudio.Copilot.dll`, assembly version `18.13.0.0` / VS `18.13.1112.25693`, marked `VSCOPILOT_API` / `VSCOPILOT_BACKEND`) and has not yet completed full Experimental Instance verification. It may break or change in VS/Copilot updates and currently lacks a reliable cancellation (`Cancelled`) signal in some scenarios; when it fails to start or becomes unavailable, the extension falls back to Output.
- Taskbar overlays and flashing are subject to Windows taskbar behavior; their display may be less predictable when multiple Visual Studio windows are grouped.
