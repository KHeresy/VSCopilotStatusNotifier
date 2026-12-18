# VS 2026 Copilot Chat 與 Agent 工作列提示

## 目標與範圍

使用者切到其他程式後，仍能從工作列辨識一般 Chat 與 Agent 的工作狀態。規劃以獨立 C# VSIX 開發，先支援 Visual Studio 2026；只讀取 GitHub Copilot Output，不解析聊天 UI，也不追蹤行內補全或 NES。工作列提示套用於 Visual Studio 主視窗；視窗啟用狀態只用來決定完成結果是否保留。

`copilot.log` 顯示 Agent 可能依序發生模型處理、工具執行、明確提問及等待回答、權限核准、恢復處理與最後完成。提問等待可用 `ask_question` 的外部工具請求與完成事件及相同 `toolCallId` 配對；權限等待則用 `PermissionRequested` / `PermissionCompleted` 及 request ID 配對。一般 `ToolExecutionStart`、模型／回合結束或單純安靜，不足以證明正在等待使用者。日誌含問題、回答和巢狀文字，因此只能取用已驗證的事件型別、狀態與必要關聯 ID，不保存或輸出內容。已在 Visual Studio 2026 Exp 的 GitHub Copilot Output 實測到所需事件；目前 Parser 以實際觀察到的 envelope 與無 envelope 格式為準，但這仍不是公開穩定介面，版本變更時必須重新驗證。

## 狀態與呈現

- **處理中：** 顯示靜態忙碌疊圖；一般工具呼叫期間仍視為處理中。
- **等待回答：** 顯示問號／對話圖示；確認收到回答後恢復忙碌。
- **等待權限核准：** 顯示獨立核准圖示；確認核准／拒絕後恢復處理或結束。
- **成功／取消：** 顯示勾號；背景保留直到切回該 VS，前景短暫顯示約 1 秒後清除。取消另記一筆至外掛專用 Output。
- **失敗：** 顯示警告；背景保留到切回，前景短暫顯示約 1 秒後清除。
- **通知設定：** 使用 Unified Settings 的兩張 ObjectArray 表格：**Foreground notifications**（`copilotStatus.notificationsForeground`）與 **Background notifications**（`copilotStatus.notificationsBackground`）。每張表針對七種狀態（Idle、Working、Waiting for an answer、Waiting for permission、Succeeded、Cancelled、Failed）提供 **Taskbar icon**、**Taskbar flash**、**System notification** 三個開關；列不可新增、移除或重新命名。工作列圖示、閃爍與系統通知各自依目前前景／背景與狀態套用；停用工作列圖示時清除 Overlay。**Debug information** 位於選項頁最底下。
- **工作列閃爍：** 使用 `FlashWindowEx`，與 Overlay 分開處理。是否閃爍由通知設定決定：等待回答或權限時使用 `FLASHW_ALL | FLASHW_TIMERNOFG` 持續閃爍，直到停用、等待解除或回到前景；其他啟用的狀態（例如失敗）使用 `FLASHW_ALL` 且 `uCount = 3`，同一狀態期間只閃一次。來源重設、來源不可用及套件卸載時停止閃爍。
- **診斷：** 啟動時建立 `Copilot Status Notifier` Output 類別。`copilotStatus.debugInformation`（位於選項頁最底下）預設為 `false`，此時僅記錄簡要狀態、通知結果與錯誤；啟用後即時加入解析事件、有效通知設定與決策、Overlay／閃爍請求、helper 啟動資訊、PID／HWND、組件內容及完整例外詳細資料。兩種模式都不記錄原始對話、工具參數或原始 Output 行。
- **優先序與保守行為：** 已配對的核准等待高於回答等待，兩者高於忙碌；已知重疊工作須全部結束才顯示終態。事件無法配對、來源中斷或格式未知時清除提示並重新同步，不以閒置推定成功。

## 實作與驗收計劃

### 1. 驗證事件格式

在相同 Visual Studio 版本取得一般 Chat、Agent 提問／回答、權限核准／拒絕、一般工具、成功、取消與失敗樣本。驗證 `Send start` 的模式、session、Agent 工作生命週期及終止事件；確認 CLI 日誌事件是否會出現在指定 Output pane。辨別實際事件與巢狀／引用日誌，確認每種等待與完成事件及關聯 ID。現有 `(default)`、`Interactive` 未證明能可靠區分模式；若無法可靠識別，不把未知工作當作 Chat 或 Agent，也不顯示猜測狀態。

### 2. 驗證 Visual Studio Output 讀取

建立獨立方案與測試專案。用 DTE 列舉並確認來源，透過 `TextDocument` 增量讀取，不切換 pane。首次連接從尾端開始；處理延遲建立、半行、超長行、截斷與重建。限制主執行緒讀取量，背景解析。驗證 Output 隱藏、切到 Build、Visual Studio 最小化時仍可讀；讀取失敗則清除提示，不改用其他訊號。

### 3. 解析與狀態測試

僅接受已驗證來源與事件格式，不搜尋提示詞／回答內文。依 session、`toolCallId`、request ID 等可用識別配對 Chat、Agent、工具、提問與權限流程；忽略一般 Warning、模型／回合結束及無關工具文字。以整次工作的確認結果判定成功、取消或失敗，避免通用完成事件覆蓋失敗或重複記錄取消。測試重疊與交錯流程、使用者回覆後恢復忙碌、核准／拒絕後續行，以及長時間無訊號的保護；無法配對或事件遺失時清除並重新同步。

### 4. 工作列圖示與紀錄

對 Visual Studio 主視窗使用 `ITaskbarList3.SetOverlayIcon`，不改原圖示或進度條。提供忙碌、問答等待、權限等待、成功與警告圖示，並按上述規則轉換及清除。新工作取代舊終態；切回時仍在等待或忙碌則保留對應圖示。取消只記錄時間與取消狀態，不搶焦點、不含提示詞、回答、識別碼或原始日誌。卸載時解除訂閱並釋放圖示。

COM 宣告必須使用 Windows SDK 的 `ITaskbarList3` IID `EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF`，且不可把 `ITaskbarList4.SetTabProperties` 插入 `ITaskbarList3` 的 vtable。成功與失敗都寫入 `Copilot Status Notifier` pane，避免只憑工作列外觀判斷 API 是否呼叫成功。

目標 HWND 不可在套件啟動時只解析一次：擴充套件以背景自動載入啟動時，Visual Studio 主視窗可能尚未建立，`IVsUIShell.GetDialogOwnerHwnd` 會回傳稍後即銷毀的過渡視窗，之後的 `SetOverlayIcon`／`FlashWindowEx` 仍回傳成功但不會顯示。因此每次需要時才解析，並以 `IsWindow`、`IsWindowVisible`、`GetAncestor(GA_ROOT)` 驗證快取；失效時重新解析，HWND 變更後要重新套用目前的 Overlay。

閃爍使用 `FLASHWINFO` 與 `FlashWindowEx`：等待狀態使用 `FLASHW_ALL | FLASHW_TIMERNOFG`，失敗使用 `FLASHW_ALL` 且 `uCount = 3`，停止使用 `FLASHW_STOP`。`FlashWindowEx` 的回傳值代表呼叫前視窗是否為 active，不是成功碼，因此診斷只記錄已發出的請求，不把回傳值當作成功或失敗。

### 5. 整合驗收

建置並執行合成事件重播測試；在 Visual Studio 2026 實驗執行個體驗證前景／背景切換、Chat 與 Agent、提問往返、權限核准與拒絕、一般工具、成功、取消、失敗、重疊、歷史輸出、來源中斷及多 Visual Studio 視窗。確認不因歷史／巢狀文字誤亮、不洩漏內容、不干擾 Output 選擇，取消只記一次。文件記載支援版本、非公開日誌格式、工作列群組及疊圖共用限制；通過後再打包。

## 依賴與主要風險

實作順序：事件格式驗證 → Output 讀取 → 狀態解析 → 工作列呈現 → 整合驗收。若指定 Output 不提供足以區分 Agent 等待狀態的穩定訊號，先回報可支援範圍；未知或格式變更時預設不提示。Copilot Output 的日誌格式可能不是公開穩定介面，因此事件格式驗證是開始實作前的關鍵關卡。

## 驗證狀態

- 工作列 Overlay 已在 Visual Studio 2026 實驗執行個體完成人工冒煙測試：觀察到 `Monitor started`、Output 附加、`SendStarted`、Busy／WaitingForAnswer／Succeeded 狀態切換與 `SetOverlayIcon succeeded`。
- 工作列閃爍已完成程式整合與單元測試，尚未在實驗執行個體完成實機驗證。
- 多個 Visual Studio 視窗共用工作列群組時的 Overlay 歸屬尚未驗證。
- 尚未逐一驗收權限拒絕、取消、失敗、背景完成、`ask_question` 回答後清除等待狀態及多個重疊 session；待辦清單見 [TODO.md](../TODO.md)。
