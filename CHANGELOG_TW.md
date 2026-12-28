# 變更記錄

本檔案記錄本專案的重要變更。

格式依據 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.1.0/)，
版本編號遵循 [語意化版本](https://semver.org/lang/zh-TW/)。

## [0.5.0] - 2026-12-28

### 新增

- 新增實驗性、opt-in 的 Primary 來源選擇：`COPILOT_STATUS_NOTIFIER_PRIMARY=output|harness`（不分大小寫，亦接受 `mef`），預設仍為 Output。`CopilotPrimarySourceHost` 只執行一個 authoritative coordinator，inactive source 的事件／狀態不會轉發。
- 新增受控 Primary 切換：狀態重建、generation 隔離、第一個 rebuild tick 的通知抑制、Harness 啟動失敗或 `Unavailable` 時自動回退 Output，以及 `SwitchTo(Output, reason)` 快速回退 API。
- 新增來源解析、單一權威路由、inactive source 隔離、切換重建、啟動／Unavailable 回退、明確回 Output、委派與 dispose 測試；完整 Release 測試增至 304 項。

### 變更

- 依使用者明確覆寫 gate 啟動 P5；P3 真實 DTE／Exp 驗收與 TC-24～TC-26 仍為暫緩且未驗證。Harness Primary 屬實驗性，不宣稱穩定支援；未經實際使用期及 VS／Copilot 更新回歸，不調整預設來源。
- Harness Primary 不再同時啟動 Shadow；Output Primary 搭配 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW` 時保留原 Shadow 行為。程式化切換至 Harness 會停止既有 Shadow；回退 Output 不自動重啟 Shadow。

## [0.4.0] - 2026-12-24

### 新增

- 新增預設關閉、唯讀的內建 Copilot Chat Harness／MEF Shadow 監控，透過 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW=1`（亦接受 `true`、`yes`、`on`）啟用；僅記錄去識別生命週期診斷，不影響 Output Primary、Store、Overlay、Flash 或 Toast。
- 新增來源就緒／恢復、session 替換、回應／工具／權限／使用者輸入生命週期與 Primary／Shadow 差異診斷；session ID 僅保留雜湊，不保存 prompt、回答、工具參數或 inline answer 內容。

### 變更

- 強化 Shadow dispatch 與診斷例外隔離，Harness／MEF callback、映射、比較或終態確認失敗均不影響 Primary 監控管線。
- 自動測試擴充至 284 項，涵蓋 mapper 關聯、adapter generation／健康／dispose、feature flag、診斷隱私、Coordinator Shadow 隔離與歷史 replay gate／過濾。
- 釐清 agent 單一工具失敗不等同回合失敗；TC-20 不列為 P4 獨立驗收案例，工具生命週期仍僅供觀察診斷，且不得誤判為回合 `Failed`。
- 回填核心 Experimental Instance 驗證：TC-21 並行 sessions、TC-22 Chat reopen／session 替換、TC-23 冷啟動／歷史 replay／真實送出已通過；TC-24～TC-26 與 P3 真實 DTE 驗收明確暫緩，不視為通過。

### 修正

- 修正歷史 Chat hydration／replay 被誤判為 live Shadow 活動：非 transcript session 先等待公開 history-readiness 邊界再訂閱、整段略過 replayed tool call，confirmation／user-input 初始狀態僅接受 `Pending`。
- 修正 Copilot 18.13 VSIX 建置：改參考擴充根目錄的 .NET Framework Harness 契約，不再參考 .NET 10 ServiceHub 同名組件。

### 已知限制

- Shadow 暫不支援一般回應取消（TC-19）：MEF 觀察來源未提供可用的 abort 訊號，因此 Shadow 可能無法產生 `Cancelled` 終態。此限制不影響 Output Primary 的取消狀態與通知；P4 暫緩處理，未來可評估自 Shadow 移除此狀態。

## [0.3.1] - 2026-12-24

### 變更

- 開發文件新增 NuGet 套件維護限制：不得脫離目標 Visual Studio／VSSDK 版本任意更新；升級前須確認組件繫結支援，並在 Experimental Instance 驗證。

### 修正

- 修正 VSIX 的 `System.Text.Json` 組件繫結：改用 VSSDK 對齊的 `10.0.10`，不再使用 `11.0.1`，避免解析 `debugger_wait` 輸出時發生 `FileNotFoundException`；測試專案同步使用相同版本。

## [0.3.0] - 2026-12-24

### 新增

- 新增「等待使用者操作」狀態：當 Copilot 等待使用者在畫面上操作時，工作列會顯示青綠色滑鼠指標圖示並持續閃爍，也可依設定顯示繁體中文系統通知。

### 變更

- 改善長時間執行 Copilot 工作時的狀態追蹤，避免工作仍在進行時狀態圖示提前消失。
- 改善 Copilot 輸出重新載入、清空或暫時無法使用後的狀態恢復，減少狀態遺漏或誤判。
- 系統通知或狀態追蹤發生錯誤時，不再影響其他通知與工作列狀態顯示。

### 修正

- 更準確辨識等待權限狀態：部分先前不會顯示等待狀態的權限要求，現在會正確顯示；自動核准的權限請求也不再誤顯示為等待中。
- 等待權限通知現在會等該 session 的輸出寫入平靜後才觸發，避免同一批自動核准的權限請求跨輪詢寫入時誤報。
- 修正工具輸出引用事件文字時被誤判為真正的提問或進度事件，避免工作列一直停在「等待回答」。
- 修正拒絕權限後可能被誤判為已取消的問題。
- 關閉 Visual Studio 視窗時，會自動清除該視窗尚未處理的系統通知，且不影響其他 Visual Studio 視窗。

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
