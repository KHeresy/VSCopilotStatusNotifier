# 變更記錄

本檔案記錄本專案的重要變更。

格式依據 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.1.0/)，
版本編號遵循 [語意化版本](https://semver.org/lang/zh-TW/)。

## [Unreleased]

### 新增

- 新增獨立的「等待使用者操作」狀態，辨識 `debugger_wait` 且 `waitMode=WaitUI` 的工具呼叫，提供青綠色滑鼠指標工作列 Overlay、持續閃爍、繁中 Toast 訊息與可設定的通知。
- 舊版六列通知設定會保留原有選擇，並自動補入新狀態的預設值。

## [0.2.2] - 2026-12-21

### 變更

- 預設 send liveness 逾時由 60 秒提高為 10 分鐘，避免在真正完成或失敗事件抵達前，因長時間沒有可辨識的進度事件而提前清除 active session。

### 修正

- Waiting for permission 現在要求待處理的權限或計畫請求在入庫後再撐過四次輸出輪詢，且同時滿足 1 秒時間下限，避免自動核准的請求因跨輪詢批次而被誤判，進而誤顯示等待 Overlay、閃爍工作列或送出通知。

## [0.2.1] - 2026-12-20

### 修正

- 可歸屬至進行中 Copilot session 的模型呼叫、助理回合、推理與訊息進度事件，現在會刷新 send liveness 逾時計時，避免工作仍在進行時 Busy 工作列圖示被提前清除。
- Copilot 輸出事件現在可正確解析有無 `HH:mm:ss:fff` 時戳前綴的格式，避免帶時戳的輸出遭忽略而導致工作列圖示未顯示。
- 擴充套件更新或重新安裝後，點選系統通知現在可正常帶出 Visual Studio；Toast helper 會在執行檔路徑變更時重建 COM 啟用器註冊，不再沿用快取中指向舊擴充套件資料夾的註冊。
- Toast helper 改以 Windows GUI 執行檔執行，顯示或啟用通知時不再出現主控台視窗。

## [0.2.0] - 2026-12-19

### 新增

- 多 session 追蹤：依明確 session ID、`eventId`／`parentId` 事件鏈與 tool/request 對應進行事件歸屬。
- 隔離 `[restore] replaying` 的歷史重播、支援 session rewind 重置，以及缺少 `Send complete` 時的 send liveness 逾時收斂。
- 每個 session 的終態通知獨立發出，避免失敗或取消的 session 抑制另一個 session 的完成通知。
- 每個活動狀態的系統通知圖示改為以 Copilot Status Notifier 應用程式圖示為底圖，並在左下角疊上對應狀態徽章。
- Toast helper 執行檔專用應用程式圖示。

### 變更

- 將權限要求圖示改為黃色警告三角形，避免和錯誤狀態無法區別。
- 通知設定表格不再包含 Idle（閒置）列。
- Windows 系統通知改用依 Visual Studio 設定檔固定的 AppUserModelID 與顯示名稱，避免擴充套件更新或重新安裝後產生重複通知來源，同時讓一般版與 Experimental Instance 各自獨立。

### 修正

- 無法歸屬的事件會進入隔離（quarantine）並記錄診斷，不再在多個 active session 間被靜默忽略或猜測。
- 前景終態確認改為逐筆清除已顯示逾時的 session，不再一次清除全部。
- 修正 Toast helper 圖示的 VSIX 封裝路徑至 `Notifications\Assets`，讓通知來源名稱、圖示與狀態圖能正確顯示。

## [0.1.6] - 2026-12-19

### 變更

- 新增擴充設定與通知狀態名稱的繁體中文（`zh-Hant`）當地語系化。
- Waiting for an answer 與 Waiting for permission 的前景預設通知改為啟用工作列閃爍、停用系統通知。
- 工作列閃爍改用 `FLASHW_ALL`，同時閃爍工作列按鈕與視窗標題列。

### 修正

- 從通知啟動 Visual Studio 時不再取消最大化或改變視窗大小；僅在視窗最小化時才還原。
- 辨識 `SessionError` 與 `SDK SessionErrorEvent` 輸出中的 Copilot 錯誤（例如 HTTP 400／429）。
- 回合結束時若有待確認的錯誤或取消，即使 `Send complete` 在同一次輪詢內抵達，也會回報 Failed 或 Cancelled，而非 Succeeded。

## [0.1.5] - 2026-12-18

### 新增

- 初始版本。
- 監看 GitHub Copilot Output 視窗，並在 Visual Studio 工作列按鈕顯示 Copilot 活動狀態。
- 各狀態的工作列 Overlay 圖示：Working、Waiting for an answer、Waiting for permission、Succeeded、Cancelled、Failed；Idle 清除 Overlay。
- 需要留意的狀態會閃爍工作列：等待回答或權限時持續閃爍，其他啟用的狀態閃爍三次。
- Waiting for an answer、Waiting for permission 與 Failed 的 Windows 系統通知。
- Unified Settings 選項頁（**工具 > 選項 > Copilot Status Notifier**），包含 **Foreground notifications** 與 **Background notifications** 兩張表，可依狀態分別切換 Taskbar icon、Taskbar flash 與 System notification。
- **Debug information** 設定，可記錄詳細診斷資訊。
- **Copilot Status Notifier** Output 類別，供查看診斷資訊。
- 擴充套件圖示與 VSIX 中繼資料（顯示名稱、描述、標籤、授權）。
