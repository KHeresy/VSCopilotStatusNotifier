# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.4.0] - 2026-12-28

### Added

- Added the **Copilot.Harness** status source for built-in Copilot Chat and made it the default. You can switch back to the legacy **Copilot output log** source in **Tools > Options > Copilot Status Notifier** under **Primary source**. It monitors read-only backend events without restarting Visual Studio and automatically falls back to **Copilot output log** if startup fails or the source becomes unavailable.
- Returning to Visual Studio from the background now automatically dismisses unhandled system notifications for that instance and stops active taskbar flashing for the current state, while preserving foreground flash settings when already in the foreground.

### Changed

- Foreground detection now checks whether the active window belongs to the current Visual Studio process ID (PID), preventing floating windows or dialogs from triggering false background/foreground transitions.

### Known Limitations

- The **Copilot.Harness** source relies on undocumented, internal Visual Studio Copilot APIs (`Microsoft.VisualStudio.Copilot.Core.dll` and `Microsoft.VisualStudio.Copilot.dll`, assembly version `18.13.0.0`, marked `VSCOPILOT_API` / `VSCOPILOT_BACKEND`) and may be affected by VS/Copilot updates.

## [0.3.1] - 2026-12-24

### Changed

- Documented that NuGet packages must not be updated independently of the targeted Visual Studio/VSSDK version; upgrades require checking assembly binding support and Experimental Instance validation.

### Fixed

- Fixed VSIX assembly binding for `System.Text.Json` by using the VSSDK-aligned `10.0.10` package instead of `11.0.1`, preventing `FileNotFoundException` when parsing `debugger_wait` output. The test project now uses the same version.

## [0.3.0] - 2026-12-24

### Added

- Added a new Waiting for user action state. When Copilot is waiting for the user to act on screen, the taskbar shows a teal mouse-pointer icon with continuous flashing, and system notifications can be configured with localized messages.

### Changed

- Improved status tracking during long-running Copilot work so the status icon no longer disappears while work is still in progress.
- Improved recovery after Copilot output is reloaded, cleared, or temporarily unavailable, reducing missed or incorrect status updates.
- Errors in system notifications or status tracking no longer affect other notifications or taskbar status display.

### Fixed

- Improved detection of the Waiting for permission state: some permission requests that previously did not show as waiting now do, and auto-approved requests no longer falsely appear as waiting.
- Waiting for permission now also requires the session's output to be quiet for the grace period, preventing false alerts when a batch of auto-approved permission requests is written across multiple polls.
- Fixed tool output that quotes event text from being mistaken for a real question or progress event, which could leave the taskbar stuck on Waiting for answer.
- Fixed permission denial sometimes being reported as Cancelled.
- Closing a Visual Studio window now clears its unhandled system notifications without affecting other Visual Studio windows.

## [0.2.2] - 2026-12-21

### Changed

- The default send liveness timeout is now 10 minutes instead of 60 seconds, preventing active sessions from being cleared during long periods without recognized progress events before real completion or failure events arrive.

### Fixed

- Waiting for permission now requires a pending permission or plan request to survive four additional output polls as well as the 1-second minimum delay, preventing auto-approved requests split across poll batches from falsely showing the waiting overlay, flashing the taskbar, or sending a notification.

## [0.2.1] - 2026-12-20

### Fixed

- Active Copilot sessions now refresh the send liveness timeout when attributable model-call, assistant-turn, reasoning, or message progress events are observed, preventing the Busy taskbar icon from clearing during ongoing work.
- Copilot output events are now parsed whether or not they include an `HH:mm:ss:fff` timestamp prefix, preventing timestamped output from being ignored and the taskbar icon from failing to appear.
- Clicking a system notification now activates Visual Studio after extension updates or reinstalls; the toast helper recreates its COM activator registration when its executable path changes instead of reusing a cached registration pointing at the previous extension folder.
- The toast helper now runs as a Windows GUI executable, preventing a console window from appearing when showing or activating notifications.

## [0.2.0] - 2026-12-19

### Added

- Per-activity notification images that combine the Copilot Status Notifier app icon with a status badge overlaid in the lower-left corner.
- Custom application icon for the toast helper executable.

### Changed

- Multi-session tracking with event attribution by explicit session ID, `eventId`/`parentId` event chains, and tool/request mappings.
- Changed the permission request icon to a yellow warning triangle that is no longer indistinguishable from the error state.
- The notification settings tables no longer include an Idle row.
- Windows system notifications now use a stable per-Visual Studio-profile app identity and display name, preventing duplicate notification sources after extension updates or reinstalls while keeping normal and Experimental instances separate.

### Fixed

- Unattributable events are quarantined with diagnostics instead of being silently dropped or guessed across multiple active sessions.
- Foreground terminal acknowledgement now clears expired terminal sessions individually rather than all at once.
- Toast helper icons are packaged under `Notifications\Assets`, so notification source names, icons, and status images are displayed correctly.

## [0.1.6] - 2026-12-19

### Changed

- Traditional Chinese (`zh-Hant`) localization for extension settings and notification state names.
- Default foreground notifications for Waiting for an answer and Waiting for permission now enable taskbar flashing and disable system notifications.
- Taskbar flashing now uses `FLASHW_ALL`, flashing both the taskbar button and the window title bar.

### Fixed

- Activating Visual Studio from a notification no longer un-maximizes or resizes the window; the window is only restored when minimized.
- Copilot errors reported via `SessionError` or `SDK SessionErrorEvent` output lines are now recognized (for example HTTP 400/429).
- A completed turn with a pending error or cancellation now reports Failed or Cancelled instead of Succeeded, even when `Send complete` arrives in the same output poll.

## [0.1.5] - 2026-12-18

### Added

- Initial release.
- Monitors the GitHub Copilot Output pane and shows Copilot activity on the Visual Studio taskbar button.
- Taskbar overlay icons for Working, Waiting for an answer, Waiting for permission, Succeeded, Cancelled, and Failed; Idle clears the overlay.
- Taskbar flashing for attention states: continuous while waiting for an answer or permission, three flashes for other enabled states.
- Windows toast notifications for Waiting for an answer, Waiting for permission, and Failed.
- Unified Settings options page (**Tools > Options > Copilot Status Notifier**) with **Foreground notifications** and **Background notifications** tables, each with per-state toggles for Taskbar icon, Taskbar flash, and System notification.
- **Debug information** setting for detailed diagnostic logging.
- **Copilot Status Notifier** Output pane for diagnostics.
- Extension icon and VSIX metadata (display name, description, tags, license).
