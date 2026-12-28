# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.5.0] - 2026-12-28

### Added

- Added experimental, opt-in Primary source selection with `COPILOT_STATUS_NOTIFIER_PRIMARY=output|harness` (case-insensitive; `mef` is also accepted). Output remains the default. `CopilotPrimarySourceHost` runs only one authoritative coordinator and ignores events/statuses from the inactive source.
- Added controlled Primary switching with state rebuild, generation isolation, notification suppression for the first rebuild tick, automatic fallback to Output when Harness startup fails or becomes unavailable, and an explicit `SwitchTo(Output, reason)` quick-return API.
- Added automated coverage for source parsing, single-authority routing, inactive-source isolation, switch rebuilds, startup/unavailable fallback, explicit return to Output, delegation, and disposal. The full Release suite is now 304 tests.

### Changed

- Started P5 by explicit user gate override while P3 real-DTE/Exp validation and TC-24 through TC-26 remain deferred and unverified. Harness Primary is experimental and is not a stable support claim; the default source will not change without a real usage period and VS/Copilot update regression.
- Harness Primary does not also start the Shadow pipeline. Output Primary with `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW` retains the existing Shadow behavior. Programmatically switching to Harness stops an existing Shadow pipeline; falling back to Output does not automatically restart it.

## [0.4.0] - 2026-12-24

### Added

- Added a default-off, read-only Harness/MEF shadow monitor for built-in Copilot Chat, enabled with `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW=1` (also `true`, `yes`, `on`). It records de-identified lifecycle diagnostics without changing the Output-based primary status, Store, Overlay, Flash, or Toast.
- Added shadow diagnostics for source readiness/recovery, session replacement, response/tool/permission/user-input lifecycle, and Primary/Shadow differences. Session IDs are hashed; prompts, responses, tool arguments, and inline-answer content are not persisted.

### Changed

- Hardened shadow dispatch and diagnostics so Harness/MEF callback, mapping, comparison, and terminal-acknowledgement failures cannot affect the primary monitoring pipeline.
- Expanded automated coverage to 284 tests, including mapper correlation, adapter generation/health/disposal, feature flag, diagnostics privacy, Coordinator shadow isolation, and history-replay gating/filtering.
- Clarified that an individual agent tool failure does not imply a failed turn. TC-20 is skipped as a standalone P4 acceptance case; tool lifecycle events remain observational and must not produce a false turn-level `Failed` state.
- Recorded core Experimental Instance validation for TC-21 parallel sessions, TC-22 Chat reopen/session replacement, and TC-23 cold start/history replay/live send. TC-24 through TC-26 and P3 real-DTE validation are explicitly deferred, not passed.

### Fixed

- Prevented historical Chat hydration/replay from being reported as live shadow activity. Non-transcript sessions now wait for the public history-readiness boundary before subscribing, replayed tool calls are ignored, and confirmation/user-input requests must initially be `Pending`.
- Fixed the Copilot 18.13 VSIX build by referencing the extension-root .NET Framework Harness contracts instead of the .NET 10 ServiceHub assembly.

### Known Limitations

- The shadow monitor does not currently support normal response cancellation (TC-19) because the MEF observation source exposes no usable abort signal. The shadow may therefore fail to produce a `Cancelled` terminal state. This does not affect Output-based primary cancellation or notifications; P4 defers this case, and the state may be removed from shadow scope later.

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
