<p align="center">
  <a href="https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier">
    <img src="CopilotStatusNotifier/Assets/CopilotStatusNotifier.png" alt="Copilot Status Notifier icon" width="128">
  </a>
</p>

# Copilot Status Notifier for Visual Studio

[繁體中文](README_TW.md)

[![Visual Studio Marketplace](https://vsmarketplacebadges.dev/version/Heresy.CopilotStatusNotifier.svg)](https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier)

Copilot Status Notifier for Visual Studio is a Visual Studio extension (VSIX) that analyzes GitHub Copilot activity and notifies you according to your settings when attention is needed or states change, making multitasking easier.

Supported notification channels:
- Taskbar icon overlay
- Taskbar flash
- Windows system notification

Notification channels for each state can be configured separately for when Visual Studio is in the foreground or background.

Two Copilot state detection methods are available:
- New Copilot.Harness internal API (default)
- Copilot output log

## Features

### Status icons

Each Copilot state shows a different badge on the Visual Studio taskbar icon:

| Working | Waiting for an answer | Waiting for permission | Waiting for user action | Succeeded | Failed |
|---|---|---|---|---|---|
| ![Working](doc/images/busy.png) | ![Waiting for an answer](doc/images/ask.png) | ![Waiting for permission](doc/images/request.png) | ![Waiting for user action](doc/images/action.png) | ![Succeeded](doc/images/successeded.png) | ![Failed](doc/images/error.png) |

### Default notifications

The defaults match the tables in **Tools > Options > Copilot Status Notifier**. Values in the table are shown as **Foreground / Background**.

| Copilot state | Taskbar icon | Taskbar flash | System notification |
|---|---|---|---|
| Working | Yes / Yes | No / No | No / No |
| Waiting for an answer | Yes / Yes | Yes / Yes | No / Yes |
| Waiting for permission | Yes / Yes | Yes / Yes | No / Yes |
| Waiting for user action | Yes / Yes | Yes / Yes | No / Yes |
| Succeeded | Yes / Yes | No / No | No / No |
| Failed | Yes / Yes | No / Yes | Yes / Yes |

Notes:
- Taskbar icons: Working shows a busy icon, Waiting for an answer a question mark, Waiting for permission a yellow warning triangle with an exclamation mark, Waiting for user action a teal mouse pointer, Succeeded a green check mark, and Failed a red circular exclamation mark; Idle clears the icon.
- Waiting for user action is triggered by a `debugger_wait` tool call with `waitMode=WaitUI`; it is distinct from a question that needs an answer.
- Taskbar flash: continuous while waiting for an answer, permission, or user action, three flashes for other enabled states.

Foreground terminal states are shown briefly (about one second); background terminal states remain until Visual Studio returns to the foreground.

The extension also adds a **Copilot Status Notifier** pane to Visual Studio's Output window for diagnostics.

### Notification settings

Open **Tools > Options > Copilot Status Notifier** to configure notifications.

![Copilot Status Notifier settings](doc/images/setting_en.webp)

Two tables control what happens while Visual Studio is in the foreground and in the background:

- **Foreground notifications**
- **Background notifications**

Each table has one row per configurable Copilot state (Working, Waiting for an answer, Waiting for permission, Waiting for user action, Succeeded, Failed) with three channels. The Idle state (no active Copilot session) is not listed; it always clears the taskbar icon and never flashes or shows a notification.

| Column | Effect |
|---|---|
| Taskbar icon | Shows the state's icon on the Visual Studio taskbar button |
| Taskbar flash | Flashes the taskbar button and window title bar: continuous while waiting for an answer, permission, or user action, three flashes for other enabled states |
| System notification | Shows a Windows system notification |

Rows cannot be added, removed, or renamed. Changes take effect without restarting Visual Studio. The defaults match the table in [Default notifications](#default-notifications).

### Status source

> **0.4.0 uses the new Copilot.Harness backend by default.** If you encounter any issues with state detection, please switch back to the legacy **Copilot output log** mechanism in **Tools > Options > Copilot Status Notifier**.

In **Tools > Options > Copilot Status Notifier**, **Primary source** selects the authoritative Copilot status source (changes take effect without restarting Visual Studio):

- **Copilot.Harness** (default): Subscribes to read-only Copilot.Harness backend events from `Microsoft.VisualStudio.Copilot.Core.dll` and `Microsoft.VisualStudio.Copilot.dll`. Automatically falls back to **Copilot output log** if startup fails or the source becomes unavailable.
- **Copilot output log** (legacy): Incrementally reads newly appended text from the **GitHub Copilot** Output pane without changing the currently selected Output pane.

The extension recognizes Copilot lifecycle and wait events from the active source, tracks sessions and related tool calls, and updates the taskbar overlay, flashing, or system notifications according to your settings. When the active source is unavailable or reset, it clears its tracked state rather than inferring success from silence.

> **Note**: `Copilot.Harness` is an undocumented internal API, and the `Copilot output log` format has no official reference specification. Future Visual Studio or GitHub Copilot updates may break detection in either mode at any time.

### Diagnostics

The extension writes diagnostics to the **Copilot Status Notifier** Output pane. To enable detailed logging, turn on **Debug information** in the extension options. See [DEVELOPMENT.md](doc/DEVELOPMENT.md#debugging-and-diagnostics) for details.

## Requirements

- Windows 10 or later, with notifications enabled for the application
- Visual Studio 2026, version 18.12 or later
- GitHub Copilot extension and its **GitHub Copilot** Output pane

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

- The extension monitors read-only Copilot.Harness backend events (or, when switched back to the legacy source, local Copilot output log) and does not intentionally store or log prompts, answers, tool arguments, or raw Output lines, including when **Debug information** is enabled. Detailed diagnostics record event types, shortened correlation identifiers, settings and notification decisions, taskbar requests, process/window identifiers, and errors.
- The default **Copilot.Harness** primary source depends on undocumented, internal Visual Studio Copilot APIs (`Microsoft.VisualStudio.Copilot.Core.dll` and `Microsoft.VisualStudio.Copilot.dll`, assembly version `18.13.0.0` / VS `18.13.1112.25693`, marked `VSCOPILOT_API` / `VSCOPILOT_BACKEND`). It may break or change in VS/Copilot updates; when it fails to start or becomes unavailable, the extension automatically falls back to Copilot output log, and you can also switch back manually in **Tools > Options > Copilot Status Notifier**.
- The legacy **Copilot output log** detection relies on lines emitted in the GitHub Copilot Output pane. If Visual Studio or GitHub Copilot changes the output format, the extension may fail to recognize states correctly.
- Taskbar overlays and flashing are subject to Windows taskbar behavior; their display may be less predictable when multiple Visual Studio windows are grouped.
