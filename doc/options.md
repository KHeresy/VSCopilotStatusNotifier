# 可調整選項規劃

本文件整理 Copilot Status Notifier 的數字參數，區分適合開放給使用者的選項、進階選項與應維持內部的實作常數。

> 狀態：以下「建議開放」與「進階」章節為規劃內容，**尚未實作**。目前已開放的設定只有 `copilotStatus.notificationsForeground`、`copilotStatus.notificationsBackground` 與 `copilotStatus.debugInformation`。

## 篩選原則

- 使用者能理解選項的意義與影響。
- 不同環境或使用偏好確實有差異。
- 調整後不會破壞事件判定或狀態正確性。
- 內部防抖、效能保護與格式細節維持固定，不暴露給使用者。

## 建議開放

| 選項 | 建議識別碼 | 目前值 | 建議範圍 | 說明 |
| --- | --- | --- | --- | --- |
| Waiting for permission 確認延遲 | `waitingForPermissionDelayMs` | 1000 ms（1 秒） | 0–3000 ms，或 `0.5 秒 / 1 秒 / 2 秒` 預設選項 | 權限或計畫請求入庫後，需同時撐過四次輪詢、此時間下限，且所屬 session 已安靜至此時間下限，才會顯示等待狀態。調低可更快提示，調高可容忍輸出管線延遲；輪詢次數護欄固定為 4，因此實際最短延遲仍約 1 秒。 |
| Send liveness 逾時 | `sendLivenessTimeoutSeconds` | 10 分鐘（600 秒） | 30–1800 秒 | 可歸屬進度事件停止更新後，多久移除進行中的 session。模型或網路較慢的環境可調高，避免 Busy 圖示提前消失。 |
| 前景終態顯示時間 | `foregroundTerminalVisibleSeconds` | 1 秒 | 0–10 秒 | Visual Studio 在前景時，`Succeeded`、`Cancelled`、`Failed` 圖示停留的時間；背景終態仍保留至下次前景確認。 |
| Taskbar flash 次數（非等待狀態） | `terminalFlashCount` | 3 次 | 1–10 次 | 非等待狀態（例如 `Succeeded`、`Failed`）的工作列閃爍次數。`WaitingForAnswer` 與 `WaitingForPermission` 維持持續閃爍。 |

### 實作備註

- 目前 Unified Settings 的擴充設定以 Boolean 與 ObjectArray 為主；若原型不支援純數值設定，優先用具語意的列舉選項（例如毫秒或秒數預設值）包裝。
- 權限確認延遲與 `PollInterval`（250 ms）及 `DefaultPermissionConfirmationPolls`（4 次）有隱性耦合；調整數值時需維持至少四次輪詢的護欄。另以 session 的 `LastActivity` 判斷安靜期，避免 Output 批次寫入造成誤報。
- 所有選項應在讀取時限制於允許範圍，無效值退回預設值。

## 進階選項

| 選項 | 建議識別碼 | 目前值 | 說明 |
| --- | --- | --- | --- |
| Stale session 逾時 | `staleSessionTimeoutMinutes` | 30 分鐘 | 想快速清除停滯 session 的使用者可能需要，但一般使用者不易理解 session 概念，建議放在進階區塊。 |
| 權限確認輪詢次數 | `permissionConfirmationPolls` | 4 次 | 與輪詢間隔強耦合，屬於實作細節；僅建議在進階模式提供。 |
| 輪詢間隔 | `pollIntervalMs` | 250 ms | 調低會增加 UI 執行緒與 DTE 查詢負擔，調高會改變所有時間語意，不建議一般開放。 |

## 不建議開放

| 常數 | 目前值 | 不開放原因 |
| --- | --- | --- |
| `IdleWithoutCompletionTimeout` | 6 秒 | 內部防漏終態事件機制，調整容易造成誤判。 |
| `ErrorConfirmationDelay` | 2 秒 | 內部錯誤確認延遲。 |
| `AbortConfirmationDelay` | 2 秒 | 內部取消確認延遲。 |
| `MaxCharsPerPoll` | 128 KB | 輸出讀取批次大小，效能與 UI 負擔護欄。 |
| `MaxLineLength` | 4096 | 過長輸出行的丟棄門檻，屬解析穩定性考量。 |
| `MaxIndexedEvents` | 100000 | 事件鏈索引上限，記憶體護欄。 |
| Toast helper 等待逾時 | 5 秒 | helper 取消註冊的內部等待時間。 |
| 通知啟動等待逾時 | 10 秒 | Toast helper 內部啟動流程等待時間。 |
| `ShortId` 截斷長度 | 8 | 日誌格式細節。 |
| `toolName` 截斷長度 | 64 | 日誌格式細節。 |
| 狀態顏色與 Overlay 幾何 | 固定設計值 | 屬視覺設計，非使用者偏好；除非未來提供主題化。 |
| `ConfigurableStateCount`、regex 格式、Win32 flags | 固定值 | 與程式結構或 Windows API 定義綑綁。 |
