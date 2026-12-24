# 模擬日誌（log_pattern）

本機 `raw/` 下的原始 `.log` 檔都是從當時的 `c.log` 直接切出的前綴或片段（byte-for-byte 相同，UTF-8 無 BOM、CRLF），沒有新增或改寫任何內容，保留作為真實樣本；例外之一是 `permission-04-shell-and-mcp-denied.log`，其來源 `c.log` 沒有時間戳，因此只在每行前補上合成的 `HH:mm:ss:fff\t` 時間戳，其餘內容不變。另 `question-04-ask-user-pending.log` 與 `question-05-ask-user-answered.log` 的來源是 `q.log`（非 `c.log`）：保留 `q.log` 原始前綴，只在開頭補上合成的 `[session-open]`／`Send start` 兩行，讓中段擷取的 `ask_user` 流程可獨立回放。`raw/` 不納入版本控制，回放測試也不需要它。

`log_pattern/` 頂層的 `.log` 是對應的簡化版（見下方「簡化策略（A 方案）」）；回放測試使用頂層的簡化版，`raw/` 的原始檔只用來對照與重新產生簡化版。

其中 `error-05`、`session-05`～`session-08`、`permission-05` 是為補齊測試缺口而手寫的合成 dummy log，不是真實樣本；`sourceLogFile` 仍依 schema 指向 `raw/` 同名路徑，但不需要實際 raw 檔。

清單已依「狀態切換偵測」的需求整理（2026-12-22）：每個保留檔案都對應一個其他檔案無法涵蓋的狀態轉移、終態、負向案例（不應發生的轉移）或目前未偵測的 gap；同一情境在不同 log 的重複版本、無狀態變化的中間快照，以及邊組合已被涵蓋的前綴都已移除。

2026-12-23 重新命名為兩階層式：`<主要情境>-<細項編號>-<描述>.log`；主要情境為 `completion`、`permission`、`plan`、`question`、`debugger`、`abort`、`session`、`error`。

## 回放測試

`scenarios.json` 定義每個 log 的預期狀態轉換（`expectedTransitions`）、禁止出現的狀態（`forbiddenActivities`）、預期診斷與終態，以及 history／replay 匯入數量。`tests/CopilotStatusNotifier.Tests/LogReplay/LogReplayScenarioTests.cs` 會用假的輸出窗格與假時鐘，把每個 log 逐行餵給真正的 `CopilotOutputMonitor` → `CopilotOutputSourceAdapter` → `CopilotSourceCoordinator` → `CopilotStateCoreAdapter` → `CopilotStateMachine`，並比對實際觀察到的狀態序列。

- 執行全部回放測試：`dotnet test tests/CopilotStatusNotifier.Tests/CopilotStatusNotifier.Tests.csproj --filter "FullyQualifiedName~LogReplayScenarioTests"`
- 33 個情境（含 `ScenarioSet_IsValid` 共 34 個測試）全部通過。
- 調整情境時只需修改 `scenarios.json`，不需要改測試程式。

## 簡化策略（A 方案）

- **保留原始檔**：原始 `<情境>.log` 移到本機 `raw/<情境>.log`，保持 byte-for-byte 不變，作為真實 log 樣本；此目錄不提交至版本控制。
- **簡化版**：頂層 `<情境>.log` 只保留會影響 parser 或狀態機的行，並把長 payload 截短；`scenarios.json` 的 `logFile` 指向頂層簡化版，`sourceLogFile` 指向 `raw/` 的原始檔。
- **驗證**：`ScenarioSet_IsValid` 要求每個頂層 `.log` 都被某個情境引用，`sourceLogFile` 符合對應的原始檔路徑，且頂層不得有 `.min.log` 檔。原始檔是否存在不影響測試。

### 保留的行

只保留會產生 `CopilotEvent` 且狀態機有處理的行：

- 流程控制：`Send start`、`Send complete`、`Send failed`、`Aborting session`、`[session-open]`、`[restore] resuming`、`[restore] replaying`、`[restore] silent resume`、`[reload]`、`Hydrating listed session`。
- 工具與權限：`ToolExecutionStart`（`name=ask_question`／`name=ask_user`／`name=debugger_wait`）、`ToolExecutionComplete`、`PermissionRequested`／`PermissionCompleted`（`kind=shell`／`kind=read`／`kind=url` 會觸發等待，`kind=custom-tool` 僅作為 envelope 事件）、`[broker-confirm] SURFACING`、`[confirmation] RESOLVED`、`[ask_question] Questions asked`、`UserInputRequestedEvent (type=user_input.requested)`、`tool result: name=ask_question`、`ExitPlanModeRequestedEvent`、`ExitPlanModeCompletedEvent`。
- 等待與錯誤：`AssistantIdleEvent`、`SessionIdle`、`SessionError`、`SDK SessionErrorEvent`、`[CliBackend Warning] SDK session exception`、`ModelCallFailureEvent`、`AssistantTurnRetryEvent`、`AbortEvent`、`SessionStartEvent`、`SessionSnapshotRewindEvent`、`Session snapshot rewind to`、`Snapshot rewind removed`、`Restore truncated`。

### 移除的行

- 進度事件（只會變成 `ActivityObserved`，不影響狀態轉換）：`AssistantReasoningDelta`、`AssistantMessageDelta`、`AssistantToolCallDelta`、`AssistantTurnStart`／`AssistantTurnEnd`、`ModelCallStartEvent`／`ModelCallFinishedEvent`／`ModelCallFinalResultEvent`、`AssistantMessageStart`、`AssistantMessage(WHOLE)`、`AssistantReasoning(WHOLE)`、`AssistantUsageEvent` 等。
- 狀態機忽略的 envelope 事件：`HookStartEvent`／`HookEndEvent`、`SessionEvent (type=unknown)`、`SessionUsageInfoEvent`、`ExternalToolRequestedEvent`／`ExternalToolCompletedEvent`、`ToolSearchActivatedEvent`、`SystemMessageEvent`、`UserMessage`、`PendingMessagesModifiedEvent`、`SessionMcpServerStatusChangedEvent`、`SessionTitleChangedEvent`、`SessionMcpServersLoadedEvent`、`SessionMcpServerToolsLoadedEvent`、`SessionInfoEvent`、`SessionToolsUpdatedEvent`、`SessionCompactionStartEvent`／`SessionCompactionCompleteEvent`、`SubagentStartedEvent`／`SubagentCompletedEvent`／`SubagentConfiguredEvent`／`SubagentSelectedEvent`、`SessionModelChange`、`AgentInterruptedEvent`、`SessionBackgroundTasksChangedEvent`、`SandboxDecisionEvent`、`SessionSkillsLoadedEvent`、`SessionIndexedSearchEvent`、`SessionCustomAgentsUpdatedEvent`、`SessionManagedSettingsResolvedEvent` 等；`SessionStartEvent` 只有 `session-01` 保留（計入 history 匯入），其餘簡化版移除。但 `question-04`／`question-05` 保留 `HookStartEvent`／`HookEndEvent`，因為它們構成 `UserInputRequestedEvent` 的 envelope parent chain。
- 沒有 parser 對應的行：`Accumulating entry created.`、`[tool registry]`、`[inject]`、`[host-tool] no invoke path`、`[host-tool] handler-invoke`、`[confirmation] REQUESTED`、`Permission requested.`、`tool call:`、`tool result:`（非 `ask_question`）等。
- 不影響狀態轉換的 restore replay 前綴（原檔第 202–306 行）：`plan-01`、`plan-02`、`question-01`～`question-03`、`abort-01` 的簡化版已移除；`session-01` 保留並把 `replaying 81 persisted event(s)` 改為 `replaying 28 persisted event(s)`（含 `SessionStartEvent` 共匯入 29 個）。

### 解析邊界

- `(type=...)` 只從 envelope 事件名稱後的 header 解析；`ToolShellOutput`、`ToolExecutionComplete`、`UserMessage` 等 payload 內即使出現 `UserInputRequestedEvent (type=user_input.requested)` 或 `(type=tool.execution_progress)`，也只視為輸出內容，不建立等待或進度事件。
- `debugger_wait` 的 `waitMode` 只讀 `args` JSON 的 top-level 欄位；其他欄位或巢狀字串中的 `WaitUI`，以及 malformed args，都不會觸發 `WaitingForAction`。

### Payload 截短

- `ToolExecutionStart`：`args="..."`；若 args JSON 的 top-level `waitMode` 為 `WaitUI` 則保留 `args="{"waitMode":"WaitUI"}"`。
- `ToolExecutionComplete`：`"..."`。
- `PermissionRequested`：`title=...`。
- `PermissionCompleted`：只保留 `requestId` 與 `result`。
- `Send start`／`Send complete`：只保留 `session`，移除 `promptChars`／`elapsedMs` 等尾端欄位。
- `[ask_question] Questions asked`／`tool result: name=ask_question`：只保留到 `session`／`brokerCallId`。
- `SessionError`／`SDK SessionErrorEvent`／`SDK session exception`：只保留前綴與 `...`。

### 時間戳

簡化版保留原始時間戳，因此等待時間與逾時判斷不變；manual permission 的 `SURFACING` → `RESOLVED` 間隔仍大於 1 秒且跨至少 4 個 poll（250 ms），確保 `WaitingForPermission` 會被觀察到。`permission-04-shell-and-mcp-denied.log` 的來源 `c.log` 沒有時間戳，使用合成的時間戳：MCP 等待 3 秒、shell 核准 2 秒、shell 拒絕 3 秒，拒絕後 300ms 的 `AbortEvent` 在 5 秒窗口內。`question-04`／`question-05` 保留 `q.log` 原始時間戳，只有前置的 `[session-open]`／`Send start` 使用合成時間戳 `15:45:46:200`（早於 `q.log` 第一行）。

合成 dummy log 的時間戳依測試目的配置：`permission-05` 讓 request／denial 跨過 1 秒 + 4 poll，且 denial → `AbortEvent` 超過 5 秒；其餘多為同 poll 或短間隔，避免無關的 grace／timeout 影響。

## 檔案情境

表格中的檔案為頂層簡化版；原始檔在 `raw/` 下同名檔案。

| 檔案 | 來源行數 | 簡化版行數 | 情境 | 預期狀態 | 目前偵測 |
|---|---|---|---|---|---|
| `completion-01-normal-completion.log` | 1–400 | 18 | 完整流程：兩次 DeepWiki 權限核准後完成 | Busy → WaitingForPermission（兩次）→ Succeeded | Busy → WaitingForPermission（兩次）→ Succeeded |
| `completion-02-idle-without-completion.log` | 1–399 | 17 | 停在 `SessionIdle`，沒有 `Send complete` | 6 秒後 Idle（不可當成 Succeeded） | Busy → WaitingForPermission（兩次）→ Busy → Idle（`SessionExpired`） |
| `permission-01-allow-all-auto-approved.log` | 1–247 | 10 | 第一次 Send 的第一個 allow-all 權限（`[confirmation] RESOLVED ... source=Auto`，同時間戳；含 `kind=read` 無 confirmation） | Busy（allow all 沒有等待） | Busy（正確） |
| `permission-02-manual-permission-pending.log` | 1–903 | 35 | 第二次 Send 的第一個 manual 權限要求，停在 `[broker-confirm] SURFACING`（前段含第一次 Send） | Succeeded → Busy → WaitingForPermission | Succeeded → Busy → WaitingForPermission |
| `permission-03-manual-permission-approved.log` | 1–904 | 36 | 第二次 Send 的第一個 manual 權限已核准（`source=LocalUser`，約 1.4 秒） | Succeeded → Busy → WaitingForPermission → Busy | Succeeded → Busy → WaitingForPermission → Busy |
| `permission-04-shell-and-mcp-denied.log` | 1–462 | 25 | MCP 權限被拒（`[broker-confirm] SURFACING` → `[confirmation] RESOLVED ... state=Rejected source=LocalUser`）與 shell 權限核准／拒絕（raw pair，無 broker-confirm）；shell 拒絕後 300ms 有 `AbortEvent`（無 `Aborting session`） | Busy → WaitingForPermission → Busy → Succeeded → Busy → WaitingForPermission → Busy → WaitingForPermission → Busy → Succeeded | 同左 |
| `permission-05-abort-after-denial-window.log` | 合成 | 6 | shell 權限拒絕後 6.001 秒才收到 `AbortEvent`（超過 5 秒窗口） | Busy → WaitingForPermission → Busy → Cancelled | 同左 |
| `plan-01-plan-mode-shell-denied.log` | 1–609 | 21 | Plan mode controller 拒絕 shell 權限（`denied-interactively-by-user`） | Busy（不是 Failed、不是 WaitingForPermission） | Busy |
| `plan-02-exit-plan-mode-pending.log` | 1–6797 | 55 | `exit_plan_mode` 已要求（`ExitPlanModeRequestedEvent`） | Busy → WaitingForPermission（約 1 秒後） | WaitingForPermission（約 1 秒後） |
| `question-01-ask-question-fault.log` | 1–3344 | 39 | 第一次 `ask_question` 工具參數錯誤（`tool fault` + `ToolExecutionComplete success=False`） | Busy（不是 Failed、不是 WaitingForAnswer） | Busy |
| `question-02-ask-question-pending.log` | 1–3415 | 41 | 第二次 `ask_question` 已送出（`[ask_question] Questions asked`） | WaitingForAnswer | WaitingForAnswer（立即） |
| `question-03-ask-question-answered.log` | 1–3416 | 42 | 使用者已回答（`tool result: name=ask_question ...`，約 15.6 秒） | WaitingForAnswer → Busy | WaitingForAnswer → Busy |
| `question-04-ask-user-pending.log` | q.log 1–241 | 6 | `ask_user` 已送出（`UserInputRequestedEvent`），等待使用者選擇 | WaitingForAnswer | WaitingForAnswer（立即） |
| `question-05-ask-user-answered.log` | q.log 1–247 | 7 | 使用者已回答（`ToolExecutionComplete`，約 3 分 6 秒） | WaitingForAnswer → Busy | WaitingForAnswer → Busy |
| `debugger-01-debugger-wait-immediate.log` | 1–3306 | 55 | 第一次 `debugger_wait`（`waitMode=WaitUI`）立即完成（`ToolExecutionStart`／`ToolExecutionComplete` 同時間戳） | Busy（沒有可見的 WaitingForAction） | Busy（正確） |
| `debugger-02-debugger-wait-pending.log` | 1–5252 | 87 | 第三次 `debugger_wait`（`waitMode=WaitUI`）已送出，等待使用者讓偵錯工具進入 break 狀態 | WaitingForAction | WaitingForAction |
| `debugger-03-debugger-wait-completed.log` | 1–5265 | 88 | 使用者手動暫停行程（`tool result: name=debugger_wait ...`，約 8.0 秒） | WaitingForAction → Busy | WaitingForAction → Busy |
| `abort-01-abort-cancelled.log` | 1–6810 | 60 | 完整內容：等待 `exit_plan_mode` 時被取消（`Aborting session`） | Busy → WaitingForAnswer → Busy → WaitingForPermission → Cancelled | 同左 |
| `abort-02-ask-abort-cancelled.log` | 1–67 | 6 | 第一次 Send 被取消（`Aborting session ... Send cancellation observed.`） | Busy → Cancelled | Busy → Cancelled |
| `abort-03-ask-second-send-start.log` | 1–98 | 10 | 第二次 `Send start` + `[model]` 模型切換（Voldemort-V4.1-Flash-max → Breeze-ASR-26）+ `[host-tool]` 警告（前段含第一次 Send 的 `Cancelled` 與其尾端事件 `AbortEvent`、`AgentInterruptedEvent`、`AssistantIdleEvent`、`SessionIdle`，以及 `[Conversations Information]` BYOK 模型管理行，後者被忽略） | Cancelled → Busy | Cancelled → Busy |
| `session-01-restore-replay.log` | 1–320 | 33 | 啟動還原 + replay 81 個 persisted events（含 7 組歷史權限），尚無 live 請求；簡化版保留 28 個 persisted events（含 `SessionStartEvent` 共匯入 29 個） | 無（只匯入 history，不產生通知） | 無 |
| `session-02-ask-reload-silent-resume.log` | 1–10 | 5 | `chatMode=ask` 的 `Send start` + `[reload]` agent 切換（debugger → ask）+ `[session-open]` + `[restore] resuming` + `silent resume`（不 replay） | Busy | Busy |
| `session-03-session-switch-404-failed.log` | 1–36 | 5 | session 切換：第一個 Send（`3e49f839`）的 RPC 失敗（`[CliBackend Warning] SDK session exception: IOException ... 404 Not Found`）；前段含 snapshot rewind／`Restore truncated` 與 `SessionCompaction` | `Busy` → `Failed`（RPC 失敗應回報 `Failed`） | `Busy` → `Failed` |
| `session-04-concurrent-sessions-complete-and-abort.log` | 1–19796 | 693 | 兩個並行 session：`a46a65d2` 完成（`Send complete`），`9c69dddc` 被取消（`Aborting session`）；含 178 組工具、159 組權限、`[confirmation] RESOLVED ... source=Auto`、`[session-open]`／`[reload]` 與 `AssistantIdleEvent`／`SessionIdle` | `Busy` → `Cancelled`（第一個 session 為 `Succeeded`，第二個為 `Cancelled`） | `Busy` → `Cancelled` |
| `session-05-quarantine-unattributed-event.log` | 合成 | 5 | 兩個 active session 時收到無 session 的 `SessionError`，應 quarantine 而不是猜 session | Busy → Succeeded（`QuarantinedCount` = 1） | 同左 |
| `session-06-replay-terminal-isolation.log` | 合成 | 7 | replay 中的 `Send failed` 只匯入 history，不終結 live session | Busy → Succeeded（replay imported = 2） | 同左 |
| `session-07-rewind-resets-only-target-session.log` | 合成 | 9 | rewind 只重置被歸屬的 session，另一個 active session 不受影響 | Busy → Succeeded | 同左 |
| `session-08-reload-binds-new-root.log` | 合成 | 7 | reload／silent resume 後，新 root 的 envelope 事件綁定回原 session | Busy → Failed | 同左 |
| `error-01-session-error.log` | 1–191 | 23 | 最終 `ModelCallFailureEvent` + `SessionError` + `[CliBackend Error] SDK SessionErrorEvent`（尚無 idle、尚無 `Send complete`） | Busy → Cancelled → Busy（`ErrorPending` 為 true，但沒有 idle 事件） | 同左 |
| `error-02-session-error-idle.log` | 1–197 | 25 | 上述錯誤後出現 `AssistantIdleEvent` + `SessionIdle`（沒有 `Send complete`） | Busy → Cancelled → Busy → 2 秒後 Failed（`Tick` 確認） | 同左 |
| `error-03-send-complete-failed.log` | 1–198 | 26 | 完整內容：`Send complete` 時 `ErrorPending` 為 true（6 次 `ModelCallFailureEvent`、5 次 `AssistantTurnRetryEvent`、`SessionError`） | Busy → Cancelled → Busy → Failed | 同左 |
| `error-04-provider-404-failed.log` | 37–87 | 7 | 新 session（`37d44652`）送出後 provider 回傳 HTTP 404（`ModelCallFailureEvent` + `SessionError` + `[CliBackend Error] SDK SessionErrorEvent`，`kind=Unknown status=404`）→ `AssistantIdleEvent` + `SessionIdle` → `Send complete`；開頭兩行空白為原檔第 37–38 行的分隔空行 | Busy → Failed | Busy → Failed（`TerminalReached` 有觸發） |
| `error-05-send-failed.log` | 合成 | 2 | `Send failed` 直接終結 active session | Busy → Failed | 同左 |

### 合成 dummy log（缺口補強）

以下六個情境不是真實 log 簡化版，而是針對早期單元測試有、回放測試缺少的行為所設計的最小合成序列；`sourceLogFile` 僅為符合 scenario schema 的 nominal path，`raw/` 不需有檔案。

- `error-05-send-failed.log`：`Send start` → `Send failed`，驗證 `SendFailed` 直接 `Failed`。
- `session-05-quarantine-unattributed-event.log`：兩個 active sessions + 無 envelope 的 `SessionError`，驗證 resolver 不猜 session，`QuarantinedCount` = 1，兩個 session 仍正常完成。
- `session-06-replay-terminal-isolation.log`：replay 中收到另一個 session 的 `Send failed`，只匯入 history；`silent resume` 後 live `Send complete` 才終結為 `Succeeded`。
- `session-07-rewind-resets-only-target-session.log`：兩個 session 中 C 被 abort，再送 parent 指向 C root 的 `SessionSnapshotRewindEvent`；只移除 C，D 完成後聚合為 `Succeeded`。
- `session-08-reload-binds-new-root.log`：`reload` + `silent resume` 後，新 root 的 `AssistantTurnRetryEvent`／`ModelCallFailureEvent` 依 root context 歸屬原 session，最後 `Failed`。
- `permission-05-abort-after-denial-window.log`：shell 權限拒絕後 6.001 秒才送 `AbortEvent`，超出 5 秒窗口，因此 `Send complete` 為 `Cancelled`。

### 提問等待：`ask_question` 與 `ask_user`

`ask_question` 與 `ask_user` 是不同情境，不是新舊版差異：

- `ask_question`：`ToolExecutionStart name=ask_question` → `[ask_question] Questions asked` → `tool result: name=ask_question`（`question-02`／`question-03`）。
- `ask_user`：`ToolExecutionStart name=ask_user` → `UserInputRequestedEvent (type=user_input.requested)` → `ToolExecutionComplete`（`question-04`／`question-05`）。

兩者都由 `ToolExecutionStart` 建立 `PendingQuestion`，再由各自的 question/request 事件進入 `WaitingForAnswer`；完成時分別由 `tool result` 或 `ToolExecutionComplete` 清除。`[user-input] SURFACING`／`RESOLVED` 目前不解析，避免在 `UserInputRequestedEvent` 之後再建立匿名等待。

`session-03-session-switch-404-failed.log` 與 `error-04-provider-404-failed.log` 原為 `35-ask-abort-tail.log`：該檔被誤操作覆蓋成 15:13 的 capture 後改名保留，並依第 37 行拆分為兩筆日誌（原 ask-abort 尾端內容已由 `abort-03-ask-second-send-start.log` 的前 79 行涵蓋）。

## 已驗證的失敗與取消

- 取消：`Aborting session <guid>. Send cancellation observed.` 會直接進入 `Cancelled`（`abort-02-ask-abort-cancelled.log`、`abort-03-ask-second-send-start.log`、`error-03-send-complete-failed.log`）；後續的 `AbortEvent`、`AgentInterruptedEvent`、`AssistantIdleEvent`、`SessionIdle` 不會改變終態。
- `Send failed`：`Send failed. session=<guid>` 會直接進入 `Failed`（`error-05-send-failed.log`）。
- 重試：`ModelCallFailureEvent` 會設定 `ErrorPending`，`AssistantTurnRetryEvent` 會清除它；重試期間沒有 `AssistantIdleEvent`／`SessionIdle`，因此 `Tick` 不會提前確認 `Failed`（重試序列都在 `error-01-session-error.log`–`error-03-send-complete-failed.log` 的前綴內）。
- 失敗：最終的 `ModelCallFailureEvent`、`SessionError`、`[CliBackend Error] SDK SessionErrorEvent` 都會設定 `ErrorPending`；`Send complete` 時 `ErrorPending` 為 true 會直接進入 `Failed`（`error-03-send-complete-failed.log`；`error-04-provider-404-failed.log` 的 `kind=Unknown status=404` 與 `error-03-send-complete-failed.log` 的 `kind=Transient status=500` 走同一條路徑）。若沒有 `Send complete`，`AssistantIdleEvent`／`SessionIdle` 後 2 秒會由 `Tick` 確認 `Failed`（`error-02-session-error-idle.log`）。
- 非狀態行：`[Conversations Information]` 的 BYOK 模型管理行（`BringYourOwnKeyManager.*`、`ManageModelsListViewModel.*`）、`[model] switching live SDK session ...`、`[host-tool] no invoke path ...`、`AgentInterruptedEvent`（ephemeral）都會被忽略（`abort-03-ask-second-send-start.log`）。
- session 切換：`Send start` 只會移除終態 session 與同 id 的 session，其他 active session 會保留；原 `session-03` 的兩段合併時，第一個 session 停在 `Busy` 會遮蔽新 session 的 `Failed`，拆分後 `session-03-session-switch-404-failed.log` 驗證第一個 session 的 `Busy → Failed`，`error-04-provider-404-failed.log` 驗證新 session 的 `Busy → Failed`。snapshot rewind／`Restore truncated`／`SessionCompaction` 事件與 `[Conversations Information]` 行都不影響狀態。
- 並行 session：`session-04-concurrent-sessions-complete-and-abort.log` 驗證兩個並行 session；第一個完成時第二個仍 active，整體維持 `Busy`，第二個被取消後兩個都 terminal，`Cancelled` 優先於 `Succeeded`。159 組 `PermissionRequested`／`PermissionCompleted` 中 shell／read／url 配對的 request/completion 間隔 ≤458ms（未達 1 秒 + 4 poll 寬限期），`kind=custom-tool` 為 envelope 事件，都不產生 `WaitingForPermission`；`[confirmation] RESOLVED ... source=Auto` 沒有對應的 `SURFACING`，也不產生等待。

## 已修正的 gap

### WaitingForPermission（manual 模式）

manual 權限等待現在由 `[broker-confirm] SURFACING entry ... brokerCallId=<id>` 開始，`[confirmation] RESOLVED ... brokerCallId=<id>` 結束；parser 會把兩者轉成以 `brokerCallId` 為 key 的 `PermissionRequested`／`PermissionCompleted`，因此沿用既有的 1 秒 + 4 poll 寬限期。`kind=custom-tool` 的原始 `PermissionRequested` 仍降級為 `Envelope` 事件（仍保留事件鏈與重播計數），因此 allow-all 即使 raw pair 跨 poll 或 completion 遺失也不會誤報。`source=Auto` 的 `RESOLVED` 沒有對應的 `SURFACING`，不會產生等待。

### shell／read／url 權限等待與拒絕（`kind=shell`、`kind=read`、`kind=url`）

shell 權限不會產生 `[broker-confirm] SURFACING`／`[confirmation] RESOLVED`，使用者決定只出現在原始 `PermissionRequested`／`PermissionCompleted` 配對（`permission-04-shell-and-mcp-denied.log`）。parser 現在把 `kind=shell`、`kind=read`、`kind=url` 的原始 `PermissionRequested` 轉成等待事件，`PermissionCompleted` 一律轉成完成事件（`result` 含 `denied`／`rejected` 時記錄拒絕時間）；`kind=custom-tool` 的原始 `PermissionRequested` 仍為 `Envelope`，allow-all 不會誤報。

manual 模式的檔案讀取授權（`view` 工具）只會出現在原始 `PermissionRequested ... kind=read` 行，不會產生 `[broker-confirm] SURFACING`／`[confirmation] RESOLVED`（例如 `PermissionRequested requestId=8d2d4fbd-a26b-4e36-90eb-1bf7431a797a kind=read toolCallId=call_566e6b8b5cc84626a3c4aded title=Read S:\_mcp\LookingGlass\package.json`，之後停在等待核准、沒有 `PermissionCompleted`）。`kind=read` 納入等待事件後，這種情況在 1 秒 + 4 poll 後會進入 `WaitingForPermission`；allow-all 的 `kind=read` 配對間隔 ≤3ms，未達寬限期，不會誤報。但若同一批 request/completion 因 Output 寫入延遲跨 poll 抵達，仍可能誤報；因此確認條件另加 session 安靜期（見架構文件）。

shell 權限被拒（`result=denied-interactively-by-user`）後會出現 `AbortEvent`，但沒有 `Aborting session ... Send cancellation observed.`。狀態機在拒絕後 5 秒內（`permissionDenialAbortWindow`）忽略 `AbortEvent`，因此 `Send complete` 仍為 `Succeeded`，不會變成 `Cancelled`；超過 5 秒的 `AbortEvent` 仍視為使用者取消（`permission-05-abort-after-denial-window.log`）。

### SDK session exception（Warning 層級）

`[CliBackend Warning] SDK session exception: ...`（`session-03-session-switch-404-failed.log`）現在會被 parser 轉成 `SessionException`，並直接將 active session 終結為 `Failed`。

## 沒有偵測到的狀態

### allow all（`source=Auto`）

allow-all 權限以 `[confirmation] RESOLVED ... state=Accepted source=Auto -> Accepted` 記錄，特徵是：

- `[confirmation] REQUESTED` 與 `RESOLVED` 同時間戳，沒有 `[broker-confirm] SURFACING`，沒有等待時間。
- allow-all 的 `kind=read` 完全沒有 `[confirmation]` 行，屬於不經確認 UI 的自動核准（manual 模式則只有原始 `PermissionRequested`／`PermissionCompleted` 配對，見「已修正的 gap」）。
- `debugger-*.log` 的 12 組 `PermissionRequested`／`PermissionCompleted result=approved` 全部同時間戳，其中只有 `debugger_attach_to_process` 有 `[confirmation]` 行（`source=Auto`）；其餘 11 組（含 `kind=shell`、`kind=custom-tool`）完全沒有 `[confirmation]` 行。

parser 現在把 `[broker-confirm] SURFACING` → `[confirmation] RESOLVED` 與 `kind=shell`／`kind=read`／`kind=url` 的原始 `PermissionRequested`／`PermissionCompleted` 視為權限等待；`kind=custom-tool` 的原始 `PermissionRequested` 降級為 `Envelope` 事件，不進入 `session.Permissions`。`source=Auto` 的 `RESOLVED` 沒有對應的 `SURFACING`，因此 allow all 不進入 `WaitingForPermission` 是正確結果；allow-all log 中的 shell 配對 request/completion 間隔 ≤458ms，未達寬限期，也不會誤報。若 completion 跨 poll 延遲，仍可能誤報；session 安靜期用於過濾這種情況。

### 工具失敗（`[CliBackend Error] tool fault`）

`ask_question` 第一次失敗時只有 `[CliBackend Error] tool fault: ...` 與 `ToolExecutionComplete ... success=False`，兩者都沒有對應的失敗判定：`tool fault` 沒有 regex，`ToolExecutionComplete success=False` 只移除 tool call，不會設定 `ErrorPending`，因此不會出現 `Failed`。`debugger-*.log` 也出現同樣的 `ask_question` 參數錯誤（`Could not derive value of type System.String from argument questions`），行為相同。

### Plan mode controller 拒絕（`denied-interactively-by-user`）

Plan mode 下的 shell 權限由 `[SdkPlanModeController Information] Rejecting non-read-only permission in Plan mode.` 拒絕，`PermissionCompleted result=denied-interactively-by-user` 與 `ToolExecutionComplete ... success=False` 都不會產生 `Failed`；`[SdkPlanModeController]` 行目前沒有 regex，被忽略。

### 其他未包含在 c.log 的情境

`user_input.requested`（`ask_user`）已由 `question-04`／`question-05` 涵蓋；`user_input.completed` 目前僅作 envelope 事件，不影響狀態。`Send failed` 已由合成的 `error-05-send-failed.log` 涵蓋；以下情境仍不在這些 log 中，因此沒有對應的模擬檔，也無法驗證目前是否偵測得到：`session.task_complete`、`session.completion_receipt`、`elicitation.*`、autopilot、MCP OAuth。
