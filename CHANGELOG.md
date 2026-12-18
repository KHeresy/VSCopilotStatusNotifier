# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.6]

### Added

- Localized settings metadata via `.vsextension/string-resources.json`.

### Changed

- Default foreground notifications for Waiting for an answer and Waiting for permission now enable taskbar flashing and disable system notifications.
- Taskbar flashing now uses `FLASHW_ALL`, flashing both the taskbar button and the window title bar.
- Default notification documentation now uses a single table with **Foreground / Background** values, including system notifications.

### Fixed

- Activating Visual Studio from a notification no longer un-maximizes or resizes the window; the window is only restored when minimized.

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
