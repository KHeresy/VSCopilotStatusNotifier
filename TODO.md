# TODO

- [ ] 在切回 Visual Studio 後，應該把系統通知清除
- [ ] 評估使用 `WM_SETICON` 修改 Visual Studio 圖示
- [ ] 加入聲音通知設定
  - 提供開啟或關閉 Copilot 狀態聲音通知的選項。
- [x] 評估個別工作列預覽顯示 Copilot 狀態文字的可行性（**不適用**）
  - 目前評估 `SetThumbnailTooltip` 沒有明確的視覺變化，因此不採用此方案。

## Phase 3 重新評估（2026-12-21 修正；2026-12-28 實機驗收暫緩）

- [x] **高：Output 截斷／清空後的 DTE offset 契約。** `CopilotOutputMonitor.ResetReader()` 改用符合 `EditPoint.MoveToAbsoluteOffset` 契約的 1-based 起點；fake `TextDocument` 同步改為 1-based、轉換讀取範圍並拒絕非法 offset。已加入截斷後第一批新事件的回歸測試；真實 DTE 的清空／截斷行為仍待 Experimental Instance 驗證。
- [x] **中：同批事件的 transition 發布例外會略過後續事件。** `CopilotSourceCoordinator` 現在逐事件處理並逐訂閱者隔離發布例外；第一筆發布失敗時，後續事件仍更新核心，終態通知仍只產生一次，失敗會寫入來源日誌。
- [x] **中：來源狀態回呼與 I/O 例外邊界未完全分離。** Available／Reset／Unavailable 統一在來源 I/O `try/catch` 外發布，並逐一隔離狀態訂閱者例外；已補三種狀態及多訂閱者回歸測試，訂閱者的 `COMException` 不會再被誤判為來源失效。
- [x] **設計債：State Core 生命週期責任分散。** `CopilotSourceCoordinator` 現在統一持有並操作 State Core 的 BeginPoll、Process、Tick、snapshot、terminal acknowledgement、reset 與 Dispose；Output adapter 只處理來源事件／健康，Controller 不再直接操作核心。
- [ ] **暫緩（2026-12-28）：** 在 Visual Studio Experimental Instance 以真實 DTE 驗證 Output 清空／截斷後第一批事件、CRLF 換行、快速清空／寫回、重連及狀態回呼例外邊界。本階段跳過，以上項目均未實機驗證；自動測試通過不等同實機通過。P5 gate 其後由使用者明確覆寫，本項仍未驗證。

## Phase 3 二次審查（2026-12-21，程式修正已完成，實機驗收待完成）

- [x] **中：Output 清空後快速寫回可能漏讀。** `CopilotOutputMonitor` 以已讀尾端最多 256 個 DTE offset 位置的 FNV-1a 雜湊與起始／結束 offset 作為錨點；即使文件尾端未縮短，也會比對已讀內容是否被替換。等長及變長替換案例在錨點內容改變時均先發布 Reset，下一次 Poll 才讀取首批新事件；已加入回歸測試。錨點不是完整文件版本機制，真實 DTE 行為仍沿用上方 Experimental Instance 待辦。
- [x] **低：回呼中 Stop／Start 後仍向後續訂閱者發布舊世代資料。** `CopilotSourceCoordinator` 在每位 transition／status 訂閱者呼叫前重新檢查 generation；舊世代不再傳給後續訂閱者，新世代回呼仍正常發布。
- [x] **低：Adapter 單一訂閱者例外可能阻斷 Coordinator。** `CopilotOutputSourceAdapter` 的 EventsReceived／StatusChanged 改為逐訂閱者隔離例外並記錄日誌，避免診斷訂閱者影響同層其他訂閱者。
- [x] 修正 Controller 仍稱 Adapter 清除 projection 的過時註解，改為 Coordinator。

## Phase 3 三次審查（2026-12-21，程式修正已完成，實機驗收待完成）

- [x] **高：錨點混用 DTE offset 與 .NET 字串長度。** `CopilotOutputMonitor` 改以 DTE 起始／結束 offset 保存錨點，並對實際 DTE 範圍文字計算雜湊，不再以 `string.Length` 反推 DTE 起點。fake `TextDocument` 模擬 CRLF 等 newline sequence 只佔一個 DTE offset；新增連續 CRLF 追加與 idle poll 不 Reset、不重播事件的回歸測試。
- [x] **低：Adapter 直接訂閱者仍可能收到舊世代回呼。** EventsReceived／StatusChanged 在每位訂閱者呼叫前重新檢查 generation；回呼中 Stop／Start／Dispose 後，後續訂閱者不再收到舊世代資料，並補上重新 attach 後新世代事件／狀態測試。

## Phase 4：Harness／MEF Shadow（核心 Exp 驗證完成，其餘項目暫緩）

- [x] 以預設關閉的 feature flag／內部設定建立唯讀 Harness／MEF Shadow adapter；不得寫入正式 Store 或觸發通知。`COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW` 僅接受 `1`、`true`、`yes`、`on`（不分大小寫），預設關閉。
- [x] 覆蓋 backend／session source 探索、dehydrated session 同 key 替換、重新訂閱、null progress、generation 與成對資源釋放；MEF source 另已處理逐來源 `SessionsReady` 聚合與 `false → true` 恢復。
- [x] 正式診斷僅保留去識別事件／健康資料，不保存 prompt、回答、工具名稱／參數、request ID、inline answer content 或原始 Output；session ID 僅保留截斷雜湊。
- [x] Shadow 事件只經 `ShadowEventsReceived` 暴露，不進入正式 State Core；dispatch、診斷、比較與終態確認例外均已隔離，不影響 Primary timer／pipeline。
- [x] 以 fake Harness 契約測試覆蓋 mapper 生命週期與關聯、adapter generation／健康／dispose、feature flag、診斷隱私與 Coordinator Shadow 隔離；完整 CLI 測試 **284 passed、0 failed、0 skipped**，主專案與 VSIX 建置成功，未出現 C# 或 `VSTHRD010` 警告。
- [x] 修正 TC-23 開啟歷史 Chat 時的 hydration replay 誤報：非 transcript session 先等待公開 `IBackendSessionHistoryReadiness.EnsureHistoryReadyAsync`，就緒後才建立 `IsResponding`、`LastActivity` 與 `ChatEvents` 訂閱；`IBackendChatToolCall.IsReplayed` 工具呼叫整段略過，confirmation／user-input 初始狀態只接受 `Pending`。新增 history gate 重試／取消／永久失敗與 replay policy 回歸測試。
- [x] 解決 Copilot 18.13 建置阻擋：VSIX 編譯參考改用 Copilot 擴充根目錄的 `Microsoft.VisualStudio.Copilot.Core.dll`（`net472`），不再參考 `Conversations.Service` 底下供 .NET 10 ServiceHub 使用的同名組件；兩者 assembly identity 同為 `18.13.0.0`，公開 Harness 契約齊全，主專案與 VSIX 已重建成功。
- [x] 定義並收斂 P4 核心驗收門檻（2026-12-28）：能力覆蓋以 TC-21 並行 sessions、TC-22 reopen／session 替換、TC-23 冷啟動／history replay／真實送出為準；漏失／誤報以無 replay `Busy`、最終回到 `Idle/0/False`、Output Primary 不受影響為門檻。真實送出前後的短暫 Shadow／Primary timing diff，以及不改變 Shadow 狀態的 resume permission observation，列為非 gating 註記。失效恢復僅採 readiness／generation／dispose 自動契約測試，不宣稱實機恢復；效能與長時間資源累積因 TC-26 暫緩而未驗證。
- [x] 在 Experimental Instance 驗證正式 Shadow adapter 核心範圍：TC-21 並行 sessions、TC-22 Chat 視窗關閉／重開的 reopen／session 替換已通過；TC-22 未觸發訂閱釋放／重建。TC-23 冷啟動／未開 Chat 通過，歷史 Chat hydration replay 修正亦於 2026-12-28 依 `ms1.log`／`ms2.log` 複測通過：76 個 persisted events replay 期間無 `ShadowDiff`，真實送出仍正常，最終回到 `Idle/0/False`。
- [ ] **暫緩（2026-12-28）：** TC-24 登入／登出、TC-25 停用／卸載、TC-26 長時間／多回合 soak。TC-24 明確排除未登入狀態驗證，logout→login round-trip 亦未執行；TC-25 真實 VS 擴充生命週期清理未驗證；TC-26 未執行，不能對記憶體、控制代碼或訂閱累積作長時間穩定性結論。三者均不列入本階段 P4 gate，也不得標記為 passed。
- [ ] TC-27 VS／Copilot 更新回歸待取得更新後執行。
- [ ] **低（暫緩）：Shadow 一般回應取消（TC-19）。** `c.log`／`cn.log` 交叉驗證顯示 CLI Backend 已有 `Send cancellation observed`／`AbortEvent`，Primary 正確進入 `Cancelled`；MEF Shadow 僅收到 responding start／activity／stop，沒有 abort observation，因此可能短暫停留 Busy、最後收斂 Idle，且沒有 `ShadowTerminal`。P4 暫不修正、不驗收此狀態，也不以 `RespondingStopped` 推測取消；未來若確認 MEF 無穩定取消訊號，評估自 Shadow 能力與差異比較移除 `Cancelled`。Primary 的取消狀態與通知不受影響。
- [x] **範圍決策：跳過工具執行失敗（TC-20）。** Agent 的單一工具呼叫失敗通常是可恢復的局部事件，可能重試、改用其他工具或繼續回答，最後仍成功；工具失敗不等同回合失敗，不要求 Shadow 產生 `Failed`，也不新增使用者通知。觀察層仍保留工具完成／失敗事件以結束等待與診斷，但不得誤判為回合 `Failed`；只有整個回應明確失敗時，才由 response-level 訊號判定。P4 不獨立實測此案例。
- [x] **Gate 覆寫（2026-12-28）：** 使用者明確決定在 P3 真實 DTE／Exp 驗收及 TC-24～TC-26 暫緩下先進入 P5。此決策只允許開始 P5 實驗性實作，不把上述項目改為通過，也不滿足 P5 的實機完成條件。Brokered Service／Hook 僅在 API-created sessions 需求下另案評估。

## Phase 5：受控 Primary 切換（2026-12-28 實驗性實作，預設仍為 Output）

- [x] 新增 VS 內建選項 `copilotStatus.primarySource`（Output／Harness，預設 Output）；`CopilotPrimarySourceHost` 只啟動一個 authoritative coordinator，inactive source 的事件／狀態不轉發。設定變更會即時切換，Harness coordinator 於首次需要時建立。
- [x] 切換時停止舊來源、啟動新來源並重置 State Core；generation 仍由 child coordinator 隔離。`IsRebuildPending` 讓 Controller 在切換／Reset 後的第一個 rebuild tick 抑制 terminal／snapshot 通知，並重置通知狀態，避免重複通知或殘留狀態。
- [x] Harness 啟動失敗或執行中 `Unavailable` 自動回退 Output；`SwitchTo(Output, reason)` 提供快速回退 API，VS 選項也可直接切回 Output，無需重啟。
- [x] Harness Primary 時不啟動 Shadow；Output Primary 且 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW` 啟用時保留原 Shadow 行為。Harness Primary 啟動失敗而回退 Output 時，不額外啟動第二個 Harness Shadow。程式化切換至 Harness 會停止既有 Shadow；回退 Output 不自動重啟 Shadow。
- [x] 新增 primary source feature parsing、單一權威路由、inactive source 隔離、切換重建、啟動失敗／Unavailable 回退、明確回 Output、延遲附加 Harness coordinator、委派與 dispose 測試；完整 Release 測試 **305 passed、0 failed、0 skipped**，主專案與 VSIX 建置成功。
- [ ] 在 Experimental Instance 驗證 Harness Primary 的實際狀態／通知、切換／回退不重複通知且不保留錯誤狀態；完成前不得宣稱 P5 穩定或更改預設來源。
- [ ] 至少經過一段實際使用期及 VS／Copilot 更新回歸後，才評估調整預設來源。

## 真實日誌發現（2026-12-22，待修正）

- [x] **高：DeepWiki 工具權限要求未被偵測為 WaitingForPermission。** 依 `c.log`（舊 session `daffdfee-a72c-4057-8317-a915d5ae3704` 第 152–160 行、第 250–258 行；新 session `fe228434-f74c-4114-98b7-845dbabf2301` 第 896–904 行、第 957–965 行）的 manual 權限要求，`PermissionRequested` 與 `PermissionCompleted result=approved` 時間戳相同，在同一個 poll 內加入後立即移除 `PendingPermission`；`IsPermissionConfirmed` 要求 4 個 poll 且 1 秒寬限期，因此永遠不成立。真正的人類等待區間是 `[confirmation] REQUESTED`／`[broker-confirm] SURFACING` → `[confirmation] RESOLVED ... state=Accepted source=LocalUser`（舊 log 約 10.4 秒、11.0 秒；新 log 約 1.4 秒、6.9 秒），但 parser 沒有對應 regex，這些行目前被忽略。
  - 後續修正（方案 A）：raw `PermissionRequested`／`PermissionCompleted` 已降級為 `Envelope` 事件，不再進入 `session.Permissions`；只有 `[broker-confirm] SURFACING` → `[confirmation] RESOLVED` 會觸發等待，避免 allow-all 在 raw pair 跨 poll 或 completion 遺失時誤報。已補 parser 與跨 poll 回歸測試。
  - 後續修正（shell 權限，`permission-04-shell-and-mcp-denied.log`）：`kind=shell` 不會產生 `[broker-confirm] SURFACING`，改由原始 `PermissionRequested`／`PermissionCompleted` 偵測等待與拒絕；shell 拒絕後的 `AbortEvent`（沒有 `Aborting session`）在拒絕後 5 秒內忽略，`Send complete` 仍為 `Succeeded` 而非 `Cancelled`。`kind=read`／`kind=url` 也比照 `kind=shell` 視為等待事件（manual 模式的檔案讀取授權只會有原始 `PermissionRequested kind=read`，沒有 `[broker-confirm] SURFACING`）；`kind=custom-tool` 的原始 `PermissionRequested` 維持 `Envelope`。
  - 修正方向：新增 `[confirmation] REQUESTED`／`[broker-confirm] SURFACING` → `[confirmation] RESOLVED` 的解析，以 `brokerCallId`（等於 `PermissionRequested` 的 `toolCallId`）關聯；只有 `source=LocalUser`（或 `[broker-confirm] SURFACING` → `RESOLVED` 區間）視為人類等待；`[broker-confirm]` 的 `requestId` 是 32 位十六進位，與 SDK GUID `requestId` 不同。
  - allow all：新 `c.log` 第一次 Send 的 4 次權限（第 247、413、414、588 行）是 `[confirmation] RESOLVED ... state=Accepted source=Auto -> Accepted`，與 `REQUESTED` 同時間戳、沒有 `[broker-confirm] SURFACING`、沒有等待；`kind=read`（第 239–240 行）完全沒有 `[confirmation]` 行。`source=Auto` 必須明確視為自動核准，不可進入 `WaitingForPermission`。
  - `PermissionCompleted result=approved` 不可當成使用者核准，只能當 SDK 層 request 建立／完成配對。
  - 回歸測試：補上「`PermissionRequested` 與 `PermissionCompleted` 同 poll 成對出現」、`[confirmation]`／`[broker-confirm]` 等待窗口（`source=LocalUser`）及 allow all（`source=Auto` 不觸發等待）的 parser／狀態機測試；現有 `PermissionRequest_ShowsWaitingOnlyAfterGracePeriod` 等測試只涵蓋兩者相隔 ≥1 秒／4 個 poll 的情況。
  - 驗證素材：`log_pattern/`（`completion-01-normal-completion.log`、`permission-01-allow-all-auto-approved.log`、`permission-02-manual-permission-pending.log`、`permission-03-manual-permission-approved.log`；其餘同情境的重複檔案已於 2026-12-22 依狀態切換驗證需求移除，見該資料夾 README）。

- [x] 在 Visual Studio instance 關閉時清除其未處理的系統通知，避免誤觸後開啟新的 Visual Studio。
  - [x] 為每次啟動的 instance 指定唯一通知群組，關閉時只清除該群組，不影響其他 instance；處理通知發送與清除的競態，以及既有未分組通知。
  - [x] 考慮當機或強制結束後的殘留通知：點擊時確認原 instance 是否仍存在，避免啟動新 instance，並評估後續清理方式。
  - [x] 在 Visual Studio Experimental Instance 驗證正常關閉、多 instance、通知發送期間關閉及異常結束後的行為。
- [ ] 在 Visual Studio Experimental Instance 驗證系統通知顯示、重複抑制、點選通知及擴充套件卸載清理。
- [ ] 在 Visual Studio Experimental Instance 逐一驗證 WaitingForPermission、權限拒絕、取消、失敗與背景完成行為。
- [ ] 在 Visual Studio Experimental Instance 驗證工作列閃爍：背景等待會閃爍、切回前景會停止、背景失敗只閃爍 3 次，以及來源重設／卸載會停止。
- [x] 確認回答 `ask_question` 後等待狀態會清除，並驗證多個重疊 session。
- [x] 驗證多個 Visual Studio 視窗共用工作列群組時的 Overlay 歸屬。
- [ ] 判斷 `chatMode`、`conversationMode`、`agentMode` 是否足以區分 Chat 與 Agent。
- [ ] 清理暫存檢查腳本與截圖。
- [x] 確認實際 `GitHub Copilot` Output pane 的提問等待訊號；`ask_question` 與 `ask_user` 是不同情境而非新舊版差異。前者為 `ToolExecutionStart name=ask_question` 搭配 `[Conversations Information] [ask_question] Questions asked for session <guid>`，後者為 `ToolExecutionStart name=ask_user` 搭配 `UserInputRequestedEvent (type=user_input.requested)`（`q.log` 未輸出 `Questions asked`）。Parser 已同時支援兩者，並以 envelope parent chain 歸屬 session；`log_pattern` 的 `question-02`～`question-05` 分別涵蓋兩種情境的等待與回答。
- [ ] 在 Visual Studio Experimental Instance 驗證實際 `debugger_wait`／`WaitUI`、同類及不同類等待重疊與解除後的通知行為；已實作範圍和限制見[架構文件](doc/copilot-status-architecture.md#p2-後續同類事件與通知的擴充性已實作實機驗收待完成)。

## 命名與過渡痕跡清理（設計債）

- [ ] **將共用的 `CopilotHarnessShadowAdapter` 重新命名並區分 Primary／Shadow 診斷邊界。**
  - 檔案與類別：`CopilotStatusNotifier\Monitoring\Harness\CopilotHarnessShadowAdapter.cs` 改名為 `CopilotHarnessSourceAdapter.cs`（類別改為 `CopilotHarnessSourceAdapter`，與 `CopilotOutputSourceAdapter` 對齊）；測試檔 `tests\CopilotStatusNotifier.Tests\CopilotHarnessShadowAdapterTests.cs` 同步改名為 `CopilotHarnessSourceAdapterTests.cs`。
  - 專案檔同步：因 `EnableDefaultItems` 為 `false`，須同步更新 `CopilotStatusNotifier.csproj` 與 `CopilotStatusNotifier.Tests.csproj` 的 `<Compile Include>` 項目。
  - 診斷與派發命名：將 adapter 內寫死的 `"Harness shadow observation mapping"`、`"Harness shadow event dispatch"`、`"Harness shadow status dispatch"` 改為依角色或中性前綴（例如由建構子傳入診斷名稱或統一使用 `"Harness source ..."`）；並檢視 `CopilotStatusNotifierController.CreateHarnessAdapterAsync` 中由 Primary／Shadow 共用的 `DispatchShadow` 與 `_log.ShadowDiagnostic(...)`，避免 Harness Primary 的診斷與例外仍被歸類為 Shadow。
  - 保留範圍：專屬於 Shadow 模式的 `CopilotHarnessShadowFeature`（`COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW`）與 `CopilotShadowDiagnostics` 維持原名。
- [ ] **將 `CopilotObjectArraySettingsPrototype.cs` 正式化命名。**
  - 檔案與類別：`CopilotStatusNotifier\Hosting\CopilotObjectArraySettingsPrototype.cs` 改名為 `CopilotUnifiedSettings.cs`（或 `CopilotSettingsDefinitions.cs`），同步更新 `CopilotStatusNotifier.csproj`；`CopilotObjectArraySettingDefinitions` 改名為 `CopilotSettingDefinitions`（目前除 ObjectArray 外亦包含 `DebugInformation` 與 `PrimarySource`），同步更新 `CopilotStatusNotifierController.cs` 中的引用。
  - 相容性邊界：只調整 C# 檔案與類別名稱，**不可變更** Unified Settings 的 category／setting IDs（`copilotStatus`、`notificationsForeground`、`notificationsBackground`、`debugInformation`、`primarySource`）或 `.vsextension` 字串資源鍵，確保既有使用者設定與 schema 遷移不受影響。
- [ ] **清理執行與驗證方式：** 上述更名以純重構 commit 獨立進行（不混入行為變更）；完成後執行 Release 方案建置（確認無新警告與 `VSTHRD010`）及完整 CLI 單元測試，並於下次 Experimental Instance 測試時確認設定頁面與日誌輸出正常。

## 驗證注意事項

- 2026-12-21：Phase 3 第一輪修正後完整 Release 測試為 **167 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Phase 3 第二輪修正後完整 Release 測試為 **173 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Phase 3 第三輪修正後完整 Release 測試為 **176 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Visual Studio Experimental Instance 初步測試正確；上述各通知通道、等待情境與多視窗項目仍待逐一驗收。
- 實驗 Visual Studio 的 `GitHub Copilot` Output pane 會記錄目前 Copilot CLI Agent 自己的工具呼叫。即使建立新 session，驗證工具仍可能寫入同一個 Output 來源，造成 Output 快速膨脹、狀態機收到驗證工具本身產生的事件，難以區分 Chat、Agent 與驗證工具造成的狀態變化。驗證時應使用受控 session，避免驗證工具污染 Output。
