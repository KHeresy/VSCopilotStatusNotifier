A Visual Studio extension (VSIX) that analyzes GitHub Copilot activity and notifies you according to your settings via taskbar icon overlays, taskbar flashing, or Windows system notifications, making multitasking easier.

Version 0.4.0 uses the new **Copilot.Harness** internal API by default; if you encounter any issues, you can switch back to the legacy **Copilot output log** source in **Tools > Options > Copilot Status Notifier**.

一個 Visual Studio 擴充套件（VSIX），透過分析 GitHub Copilot 的活動狀態，在需要使用者介入或狀態變化時，根據設定以工作列圖示狀態、工作列閃爍或系統通知提醒使用者，方便多工操作。

0.4.0 版預設使用新的 **Copilot.Harness** 內部 API；如果遇到狀態辨識異常或其他問題，可在 **工具 > 選項 > Copilot 狀態通知** 切換回舊的 **Copilot 輸出日誌** 機制。

Supported states／支援的狀態：

| Status／狀態 | Icon／圖示 |
|---|---|
| Working／處理中 | ![Working／處理中](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/busy.png) |
| Waiting for an answer／等待回答 | ![Waiting for an answer／等待回答](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/ask.png) |
| Waiting for permission／等待權限核准 | ![Waiting for permission／等待權限核准](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/request.png) |
| Waiting for user action／等待使用者操作 | ![Waiting for user action／等待使用者操作](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/action.png) |
| Succeeded／成功 | ![Succeeded／成功](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/successeded.png) |
| Failed／失敗 | ![Failed／失敗](https://github.com/KHeresy/VSCopilotStatusNotifier/raw/main/doc/images/error.png) |

See Detail／詳細說明： https://github.com/KHeresy/VSCopilotStatusNotifier

- Changelog／更新紀錄：[English](https://github.com/KHeresy/VSCopilotStatusNotifier/blob/main/CHANGELOG.md)｜[繁體中文](https://github.com/KHeresy/VSCopilotStatusNotifier/blob/main/CHANGELOG_TW.md)
- Known issues／已知問題：[English](https://github.com/KHeresy/VSCopilotStatusNotifier/blob/main/KNOWN_ISSUES.md)｜[繁體中文](https://github.com/KHeresy/VSCopilotStatusNotifier/blob/main/KNOWN_ISSUES_TW.md)