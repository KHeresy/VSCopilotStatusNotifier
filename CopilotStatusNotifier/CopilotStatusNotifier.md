# VS 2026 Copilot Chat 與 Agent 工作列提示

## 目標與範圍

使用者切到其他程式後，仍能從工作列辨識一般 Chat 與 Agent 的工作狀態。規劃以獨立 C# VSIX 開發，先支援 Visual Studio 2026；只讀取 GitHub Copilot Output，不解析聊天 UI，也不追蹤行內補全或 NES。工作列提示套用於 Visual Studio 主視窗；視窗啟用狀態只用來決定完成結果是否保留。

`copilot.log` 顯示 Agent 可能依序發生模型處理、工具執行、明確提問及等待回答、權限核准、恢復處理與最後完成。提問等待可用 `ask_question` 的外部工具請求與完成事件及相同 `toolCallId` 配對；權限等待則用 `[broker-confirm] SURFACING` / `[confirmation] RESOLVED` 及 `brokerCallId` 配對。原始 `PermissionRequested` / `PermissionCompleted` 是 SDK 層 request/complete 配對，allow-all 會立即自動核准，一般不作為等待訊號；但 `kind=shell`、`kind=read`、`kind=url` 的權限不會產生 `[broker-confirm] SURFACING`，因此這些權限改以原始配對作為等待訊號。`debugger_wait` 且 args JSON top-level `waitMode=WaitUI` 代表等待使用者在 UI 執行操作，與一般提問分開追蹤。一般 `ToolExecutionStart`、模型／回合結束或單純安靜，不足以證明正在等待使用者。日誌含問題、回答和巢狀文字，因此只能取用已驗證的事件型別、狀態與必要關聯 ID，不保存或輸出內容。Envelope 的 `(type=...)` 只從事件名稱後的 header 解析，payload 內的事件文字不可偽造事件型別；`debugger_wait` 也只讀 args 的 top-level `waitMode`，避免巢狀字串誤觸。已在 Visual Studio 2026 Exp 的 GitHub Copilot Output 實測到所需事件；目前 Parser 以實際觀察到的 envelope 與無 envelope 格式為準，但這仍不是公開穩定介面，版本變更時必須重新驗證。

## 狀態與呈現

- **處理中：** 顯示靜態忙碌疊圖；一般工具呼叫期間仍視為處理中。
- **等待回答：** 顯示問號／對話圖示；確認收到回答後恢復忙碌。
- **等待權限核准：** 顯示橘色三角形驚嘆號；確認核准／拒絕後恢復處理或結束。
- **等待使用者操作：** 顯示青綠色滑鼠指標；`debugger_wait` 的 `WaitUI` 工具完成後恢復處理或結束。
- **成功／取消：** 顯示勾號；背景保留直到切回該 VS，前景短暫顯示約 1 秒後清除。取消另記一筆至外掛專用 Output。
- **失敗：** 顯示警告；背景保留到切回，前景短暫顯示約 1 秒後清除。
- **通知設定：** 使用 Unified Settings 的兩張 ObjectArray 表格：**Foreground notifications**（`copilotStatus.notificationsForeground`）與 **Background notifications**（`copilotStatus.notificationsBackground`）。每張表針對七種可設定的狀態（Working、Waiting for an answer、Waiting for permission、Waiting for user action、Succeeded、Cancelled、Failed）提供 **Taskbar icon**、**Taskbar flash**、**System notification** 三個開關；列不可新增、移除或重新命名。Idle（無進行中工作）不在表中，一律清除 Overlay 且不閃爍、不通知；啟動時會移除舊版設定中的 Idle 列，並在完整的舊六列表格中補入 Waiting for user action 預設列，同時保留其餘自訂值。工作列圖示、閃爍與系統通知各自依目前前景／背景與狀態套用；停用工作列圖示時清除 Overlay。**Debug information** 位於選項頁最底下。
- **系統通知（Toast）：** 非終態的 Working、Waiting for an answer、Waiting for permission、Waiting for user action 在符合前景／背景設定且聚合狀態改變時可發出 Toast，同一狀態不重複發送；終態則在每個 session 進入 Succeeded、Cancelled 或 Failed 時各自發出，不受聚合終態優先序遮蔽。套用通知設定時會以目前狀態建立去重基準，避免立即重複提示。
- **工作列閃爍：** 使用 `FlashWindowEx`，與 Overlay 分開處理。是否閃爍由通知設定決定：等待回答、權限或使用者操作時使用 `FLASHW_ALL | FLASHW_TIMERNOFG` 持續閃爍，直到停用、等待解除或回到前景；其他啟用的狀態（例如失敗）使用 `FLASHW_ALL` 且 `uCount = 3`，同一狀態期間只閃一次。來源重設、來源不可用及套件卸載時停止閃爍。
- **診斷：** 啟動時建立 `Copilot Status Notifier` Output 類別。`copilotStatus.debugInformation`（位於選項頁最底下）預設為 `false`，此時僅記錄簡要狀態、通知結果與錯誤；啟用後即時加入解析事件、有效通知設定與決策、Overlay／閃爍請求、helper 啟動資訊、PID／HWND、組件內容及完整例外詳細資料。兩種模式都不記錄原始對話、工具參數或原始 Output 行。
- **優先序與保守行為：** 已配對的核准等待高於回答等待，回答等待高於使用者操作等待，三者高於忙碌；已知重疊工作須全部結束才顯示終態。事件無法歸屬時進入 quarantine 並記錄診斷，不猜測 session；來源中斷或格式未知時清除提示並重新同步，不以閒置推定成功。來源健康另以 Unknown／Healthy／Unavailable 記錄；Unavailable 的視覺清除是相容性重置，不代表已知 Idle 或任何終態。
- **多 session 聚合：** 圖示、Overlay 與閃爍使用單一聚合狀態，不輪播個別 session 圖示；有 active session 時依 Waiting for permission > Waiting for an answer > Waiting for user action > Working，無 active session 時依 Failed > Cancelled > Succeeded。終態系統通知則在每個 session 進入終態時獨立發出，避免優先序遮蔽其他 session 的結果。

## 狀態判定條件

狀態由 `CopilotStateMachine` 依 `CopilotEventParser` 解析出的已驗證事件維護。P2 以 `CopilotStateCoreAdapter` 將標準化事件、Tick、snapshot 與有序 transition outputs 接到此狀態機；P3 再由 `CopilotOutputSourceAdapter` 與 `CopilotSourceCoordinator` 封裝 Output 來源、健康管理及 generation 隔離，舊 generation 或 Shadow 事件不會進入正式 State Core。Controller 在狀態處理外發布 diagnostic／terminal outputs，通知仍由通知協調器執行，核心不引入通知或 VS SDK 依賴。事件行必須從行首符合已知 envelope（`[CliBackend Information]`／`[CliBackend Error]`、可選的 `<< [id=…]`）或 `[Conversations Information]`；巢狀或工具輸出內容中的相同文字不會被當成事件。所有 `<< [id=… parent=…]` 行（包含未辨識的 envelope 事件）都會保留 `id`、`parent`、`ephemeral` 與事件名稱，供建立 session 事件鏈。

### 事件歸屬

事件依下列順序歸屬到 session。Output adapter 負責來源格式解析與來源內 correlation ID；需要 active session、root context 或事件鏈的最終歸屬由 State Core 的 `CopilotAttributionResolver` 保守處理，無法確定時隔離，不由 adapter 猜測。

1. 事件行帶有明確 session id（例如 `Send start`、`Send complete`、`Send failed`、`Aborting session`、`Questions asked`、`session-open`、`reload`、`silent resume`、`Restore truncated`）。
2. envelope 事件的 `id` 已建立歸屬，或可沿 `parent` 鏈追溯到已知事件；事件鏈的 root 可由最近的 `session-open`／`[restore] resuming`／`reload`／`Send start` context 綁定。
3. `toolCallId` 或 `requestId` 已由同 session 的 `ToolExecutionStart`／`[broker-confirm] SURFACING` 建立對應。
4. 無 envelope 的 legacy 事件，僅在目前只有一個 active session 時套用到該 session。
5. 仍無法歸屬時進入 quarantine：不猜測、不套用到所有 active session、不靜默丟棄，並遞增隔離計數與寫入 `Diagnostic; area=Quarantine; ...`。

### 事件與作用

| 事件（日誌特徵） | 對象 | 作用 |
| --- | --- | --- |
| `[session-open] session=<guid>`、`Hydrating listed session <guid>`、`[restore] resuming existing session <guid>` | 明確 session | 更新目前事件鏈 root context 並記錄診斷 |
| `[reload] ... replacing SDK session <guid>` | 明確 session | 更新 root context；若正在重播則結束重播 |
| `[restore] replaying N persisted event(s)` | 最近 root context | 進入 replay scope，見「重播與 rewind」 |
| `[restore] silent resume of session <guid>` | 明確 session | 更新 root context 並結束重播 |
| `Send start. session=<guid>` | 該 session | 結束進行中的重播，先移除所有終態，再以全新 active session 取代同 ID 的既有狀態 |
| `Send complete. session=<guid>` | 該 session | 立即結束 active session；結果見「終態判定」 |
| `Send failed.`／`Send error. session=<guid>` | 該 session | 立即以 Failed 結束 |
| `Aborting session <guid>. Send cancellation observed.` | 該 session | 立即以 Cancelled 結束 |
| `AbortEvent` | 依事件歸屬 | 標記取消待確認（`AbortPendingSince`）；若 5 秒內有權限拒絕（`PermissionDeniedSince`）則忽略（shell 權限拒絕會附帶 `AbortEvent`，不是使用者取消） |
| `ModelCallFailureEvent`、`ErrorEvent`、`SessionError`、`SDK SessionErrorEvent` | 依事件歸屬 | 標記錯誤待確認（`ErrorPending`／`ErrorPendingSince`） |
| `AssistantTurnRetryEvent` | 依事件歸屬 | 清除 `ErrorPending` 與閒置時間 |
| `ToolExecutionStart`（含 `toolCallId`、`name`） | 依 `toolCallId`、事件鏈或單一 active session | 記錄工具呼叫與 session 對應，清除錯誤、取消待確認與閒置時間；`name=ask_question` 時附加到尚未綁定的提問或先建立項目（等待狀態仍由 `Questions asked` 設定）；`name=debugger_wait` 且 args JSON top-level `waitMode=WaitUI` 時建立使用者操作等待 |
| `ToolExecutionComplete`（含 `toolCallId`、`success`） | 依 `toolCallId`、事件鏈或單一 active session | 移除工具呼叫、對應的提問項目與使用者操作等待，清除錯誤、取消待確認與閒置時間；`success=False` 不代表整個 session 失敗 |
| `[ask_question] Questions asked for session <guid>` | 該 session | 建立或標記待回答（`IsWaiting`） |
| `UserInputRequestedEvent (type=user_input.requested)` | 依事件歸屬 | 建立或標記待回答（`IsWaiting`）；`type` 只取自事件 header，payload 內的相同文字不算 |
| `tool result: name=ask_question brokerCallId=<id>` | 依事件鏈或 `toolCallId`／單一 active session | 標記該提問已完成並解除等待 |
| `[broker-confirm] SURFACING entry requestId=<id> tool=<tool> brokerCallId=<id>` | 依事件鏈或單一 active session | 記錄待核准權限請求與請求時間（以 `brokerCallId` 為 key） |
| `[confirmation] RESOLVED tool=<tool> brokerCallId=<id> state=<state> source=<source> -> <result>` | 依 `brokerCallId`、事件鏈或單一 active session | 移除權限請求並解除等待；拒絕也會解除，不算失敗 |
| `PermissionRequested`／`PermissionCompleted`（原始 SDK 事件） | 依事件鏈 | `kind=shell`／`kind=read`／`kind=url` 的 `PermissionRequested` 建立權限等待，`PermissionCompleted` 移除並解除等待（`result` 含 `denied`／`rejected` 時記錄拒絕時間）；`kind=custom-tool` 的 `PermissionRequested` 僅保留為 envelope 事件，不建立等待；allow-all 會立即自動核准 |
| `ExitPlanModeRequestedEvent`／`ExitPlanModeCompletedEvent` | 依事件歸屬 | 設定／清除計畫等待 |
| `SessionIdle`／`AssistantIdleEvent` | 依事件歸屬 | 只記錄閒置起始時間，不清除錯誤、取消待確認或等待項目 |
| `SessionSnapshotRewindEvent` | 依事件鏈歸屬 | 重置該 session，見「重播與 rewind」 |
| `Restore truncated N event(s). session=<guid>` | 明確 session | 重置該 session 狀態與歷史計數 |

除 lifecycle 標記外，事件都先經過上述歸屬流程；多個 active session 且無法由明確 session、事件鏈或 tool/request 對應時一律隔離並記錄診斷，不再套用單一 active fallback。事件鏈與 tool/request 對應保留在記憶體索引中（最多 100000 筆事件），session 結束、rewind 或重設時清除該 session 的 tool/request 對應。

### 重播與 rewind

- `[restore] replaying N` 後進入 replay scope，scope session 取最近的 root context。`SessionStartEvent` 與標記為 `ephemeral` 的事件不計入 N；其餘非 ephemeral envelope 事件逐筆計數，達到 N、遇到 `reload`、`silent resume`、新的 `Send start` 或 `Restore truncated` 時結束重播。重播期間事件只交給 `CopilotHistoryImporter` 並標記 `origin=Replay`，不驅動 live 狀態、不產生通知；事件鏈索引仍會建立，讓後續 live 事件可追溯。無法歸屬的重播事件仍會隔離並記錄診斷，但會消耗其重播計數。
- `SessionSnapshotRewindEvent` 依事件鏈歸屬後，與 `Restore truncated ... session=<guid>` 都會重置該 session 的 active／terminal／工具／權限／提問／計畫狀態及 tool/request 對應，不影響其他 session；`Session snapshot rewind to` 與 `Snapshot rewind removed` 只記錄診斷。

### 進行中狀態（有 active session 時）

| 狀態 | 條件 |
| --- | --- |
| Waiting for permission | 任一 active session 的 `SURFACING` 權限請求、`kind=shell`／`kind=read`／`kind=url` 權限請求或計畫等待，自入庫後已歷經至少 4 次輪詢（`BeginPoll`）、已達 1 秒時間下限，且所屬 session 已安靜至少 1 秒；確認後 latch 至該請求完成 |
| Waiting for an answer | 未達上述條件，且任一 active session 有 `IsWaiting` 且未完成的提問（無寬限期） |
| Waiting for user action | 未達上述條件，且任一 active session 有尚未完成的 `debugger_wait`／`WaitUI` 工具呼叫 |
| Working（Busy） | 其餘情況；包含寬限期內的權限／計畫請求與一般工具執行 |

優先序為 Waiting for permission > Waiting for an answer > Waiting for user action > Working。等待解除後若其他 session 仍在處理即恢復 Working。`ToolExecutionComplete success=False` 只移除該工具呼叫，不影響 session 狀態。

### 無 active session 時的終態

| 狀態 | 條件 |
| --- | --- |
| Failed | 任一終態 session 的結果為 Failed |
| Cancelled | 無 Failed，且任一終態 session 的結果為 Cancelled |
| Succeeded | 其餘終態 session |
| Idle | 沒有任何 active 或終態 session |

終態優先序為 Failed > Cancelled > Succeeded；`TerminalSince` 取最後一筆終態的時間。新 `Send start` 會移除終態 session；前景時 `AcknowledgeTerminal(now, minimumAge)` 會逐筆清除已顯示滿 1 秒的終態 session，背景則保留到下一個前景輪詢；`AcknowledgeTerminal()` 保留作為明確清除全部終態。系統通知在每個 session 進入終態時獨立發出，overlay 才使用上述聚合優先序，避免失敗／取消吞噬另一個 session 的成功通知。

#### 終態判定

session 只在以下情況進入終態：

1. `Send failed.` → Failed；`Aborting session` → Cancelled。
2. `Send complete.` → 依待處理狀態決定：`ErrorPending` → Failed；否則 `AbortPendingSince` → Cancelled；否則 Succeeded。即使 `Send complete` 與錯誤事件在同一次輪詢內抵達、Tick 尚未確認，也以錯誤為準。
3. Tick 確認錯誤：`ErrorPending` 且已有 `IdleSince`，且距 `ErrorPendingSince` 與 `IdleSince` 都滿 2 秒 → Failed。
4. Tick 確認取消：`AbortPendingSince` 且已有 `IdleSince`，且距 `AbortPendingSince` 與 `IdleSince` 都滿 2 秒 → Cancelled。
5. 期間若發生重試或後續活動（工具、提問／回答、權限、計畫），會清除對應的待確認旗標，之後的 `Send complete` 仍可判為 Succeeded。

### 非終態清除與時間常數

- 無 `Send complete` 的閒置：有 `IdleSince`、目前沒有待處理等待，且閒置滿 6 秒 → 直接移除 session，不產生終態（回到 Idle 或只剩其他 session）。
- 過期保護：非等待中且距最後一次已辨識活動滿 10 分鐘（600 秒；send liveness timeout）→ 移除 session，不產生終態；可歸屬的模型／助理進度事件（模型呼叫、回合開始／結束、助理輸出增量）會刷新活動時間，避免工作持續輸出時仍因沒有完成事件而誤清 Working。另有 30 分鐘 stale 保護。
- 等待中的 session（已過寬限期的權限／計畫等待、待回答提問，或使用者操作等待）不被上述 6 秒閒置、10 分鐘 liveness 或 30 分鐘過期清除。
- 輪詢間隔 250 ms；權限／計畫寬限期 1 秒，且確認前需所屬 session 安靜 1 秒；錯誤與取消確認延遲各 2 秒；前景終態最短顯示 1 秒；send liveness 10 分鐘；stale 30 分鐘。
- 來源重設或不可用時呼叫 `Reset()`，清除所有 session、索引、重播階段與關聯，不推定任何結果；這是相容性投影清理，來源健康不由七種工作狀態表示。Source Coordinator 會在狀態處理前隔離舊 generation；重連從目前 Output 尾端開始，不重放離線 backlog。
- `BeginPoll()` 是權限／計畫等待確認的必要輪詢邊界，不能由單純時間 Tick 取代。Controller、Output monitor 與 State Machine 使用可注入的 `ICopilotClock` 取得觀察時間；Output 事件時間仍代表觀察時間，不是來源保證的發生時間。

## 實作與驗收計劃

### 1. 驗證事件格式

在相同 Visual Studio 版本取得一般 Chat、Agent 提問／回答、權限核准／拒絕、一般工具、成功、取消與失敗樣本。驗證 `Send start` 的模式、session、Agent 工作生命週期及終止事件；確認 CLI 日誌事件是否會出現在指定 Output pane。辨別實際事件與巢狀／引用日誌，確認每種等待與完成事件及關聯 ID。現有 `(default)`、`Interactive` 未證明能可靠區分模式；若無法可靠識別，不把未知工作當作 Chat 或 Agent，也不顯示猜測狀態。

### 2. 驗證 Visual Studio Output 讀取

建立獨立方案與測試專案。用 DTE 列舉並確認來源，透過 `TextDocument` 增量讀取，不切換 pane。首次連接從尾端開始；處理延遲建立、半行、超長行、截斷與重建。限制主執行緒讀取量，背景解析。驗證 Output 隱藏、切到 Build、Visual Studio 最小化時仍可讀；讀取失敗則清除提示，不改用其他訊號。

### 3. 解析與狀態測試

僅接受已驗證來源與事件格式，不搜尋提示詞／回答內文。依 session、`toolCallId`、request ID 等可用識別配對 Chat、Agent、工具、提問與權限流程；忽略一般 Warning、模型／回合結束及無關工具文字。以整次工作的確認結果判定成功、取消或失敗，避免通用完成事件覆蓋失敗或重複記錄取消。測試重疊與交錯流程、使用者回覆後恢復忙碌、核准／拒絕後續行，以及長時間無訊號的保護；無法配對或事件遺失時清除並重新同步。

### 4. 工作列圖示與紀錄

對 Visual Studio 主視窗使用 `ITaskbarList3.SetOverlayIcon`，不改原圖示或進度條。提供忙碌、問答等待、權限等待、使用者操作等待、成功與警告圖示，並按上述規則轉換及清除。新工作取代舊終態；切回時仍在等待或忙碌則保留對應圖示。取消只記錄時間與取消狀態，不搶焦點、不含提示詞、回答、識別碼或原始日誌。卸載時解除訂閱並釋放圖示。

COM 宣告必須使用 Windows SDK 的 `ITaskbarList3` IID `EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF`，且不可把 `ITaskbarList4.SetTabProperties` 插入 `ITaskbarList3` 的 vtable。成功與失敗都寫入 `Copilot Status Notifier` pane，避免只憑工作列外觀判斷 API 是否呼叫成功。

目標 HWND 不可在套件啟動時只解析一次：擴充套件以背景自動載入啟動時，Visual Studio 主視窗可能尚未建立，`IVsUIShell.GetDialogOwnerHwnd` 會回傳稍後即銷毀的過渡視窗，之後的 `SetOverlayIcon`／`FlashWindowEx` 仍回傳成功但不會顯示。因此每次需要時才解析，並以 `IsWindow`、`IsWindowVisible`、`GetAncestor(GA_ROOT)` 驗證快取；失效時重新解析，HWND 變更後要重新套用目前的 Overlay。

閃爍使用 `FLASHWINFO` 與 `FlashWindowEx`：等待狀態使用 `FLASHW_ALL | FLASHW_TIMERNOFG`，失敗使用 `FLASHW_ALL` 且 `uCount = 3`，停止使用 `FLASHW_STOP`。`FlashWindowEx` 的回傳值代表呼叫前視窗是否為 active，不是成功碼，因此診斷只記錄已發出的請求，不把回傳值當作成功或失敗。

### 5. 整合驗收

建置並執行合成事件重播測試；在 Visual Studio 2026 實驗執行個體驗證前景／背景切換、Chat 與 Agent、提問往返、權限核准與拒絕、`debugger_wait`／`WaitUI` 使用者操作等待、一般工具、成功、取消、失敗、重疊、歷史輸出、來源中斷及多 Visual Studio 視窗。確認新狀態的青綠色滑鼠指標 Overlay、持續閃爍與背景 Toast，以及工具完成後的狀態清除；確認不因歷史／巢狀文字誤亮、不洩漏內容、不干擾 Output 選擇，取消只記一次。文件記載支援版本、非公開日誌格式、工作列群組及疊圖共用限制；通過後再打包。

## 依賴與主要風險

實作順序：事件格式驗證 → Output 讀取 → 狀態解析 → 工作列呈現 → 整合驗收。若指定 Output 不提供足以區分 Agent 等待狀態的穩定訊號，先回報可支援範圍；未知或格式變更時預設不提示。Copilot Output 的日誌格式可能不是公開穩定介面，因此事件格式驗證是開始實作前的關鍵關卡。

## 驗證狀態

- 工作列 Overlay 已在 Visual Studio 2026 實驗執行個體完成人工冒煙測試：觀察到 `Monitor started`、Output 附加、`SendStarted`、Busy／WaitingForAnswer／Succeeded 狀態切換與 `SetOverlayIcon succeeded`。
- 工作列閃爍已完成程式整合與單元測試，尚未在實驗執行個體完成實機驗證。
- `WaitingForAction` 的 parser、狀態生命週期、通知設定與閃爍已通過單元測試；青綠色滑鼠指標 Overlay、實際 `WaitUI` 流程與背景 Toast 尚未完成實驗執行個體驗證。
- 多個 Visual Studio 視窗共用工作列群組時的 Overlay 歸屬尚未驗證。
- 多 session 歸屬、重播隔離、rewind 重置、send liveness 與逐 session 終態通知已完成程式整合與單元測試（含 `multi-session.log` 的行為回歸案例）；P0 合約測試另涵蓋非終態 Toast、設定套用去重、來源健康與固定時鐘邊界。P1 已將通知政策與平台 dispatch 分離，並以 fake dispatcher 驗證設定、去重、通道順序、故障隔離與終態一次性。P2 已加入 State Core adapter 與舊／新入口 parity 測試，並補上 `IsUserActionWait` 的雙向 metadata 映射與 WaitUI 回歸案例。P3 已加入 Output Source adapter、Source Coordinator、generation 隔離、重連與卸載契約測試；完整 CLI 測試為 **163 passed、0 failed、0 skipped**，主 VSIX Release 完整重建成功且未出現 `VSTHRD010`。權限拒絕、取消、失敗、背景完成、`ask_question` 回答後清除等待狀態及多個重疊 session 仍待實驗執行個體人工驗收；待辦清單見 [TODO.md](../TODO.md)。
