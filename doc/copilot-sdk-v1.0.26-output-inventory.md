# Copilot SDK v1.0.26 輸出與狀態追蹤盤查

> 文件目的：作為 `VSCopilotStatusNotifier` 分析器的證據索引與後續改造依據。
>
> 本文件是**固定版本的靜態盤查**，不是 Visual Studio 私有輸出格式的保證，也不是把所有 SDK 字串轉成 regex 的清單。

## 1. 範圍、版本與證據等級

### 1.1 固定版本

| 項目 | 值 | 證據 |
|---|---|---|
| SDK tag | `v1.0.26` | 官方 repository tag |
| SDK commit | `f527e6134f9b38980af8aa796b4c959458a88769` | 固定 checkout |
| commit 主旨 | `Update SDK snapshot for Copilot CLI 1.0.103` | 固定 checkout |
| SDK protocol version | `3` | `sdk-protocol-version.json` |
| Node.js bundled CLI version | `1.0.103` | `nodejs/package.json` |
| 使用者推測的 VS 內部版本 | `1.0.26.0` | 尚未對實際 VS 安裝驗證 |

SDK tag、CLI 版本、VS 擴充套件版本與 VS 內部 runtime 版本不是同一個版本號。本文件只對上述 SDK checkout 的公開原始碼負責。

### 1.2 證據等級

- **A — 公開原始碼直接確認**：generated bindings、明確的 RPC 註冊、明確的 logger/process 呼叫。
- **B — 多個 SDK binding 或文件交叉支持**：可作為語義設計依據，但仍不等於 VS Output 文字契約。
- **C — 候選或推論**：來自靜態字串掃描、其他語言實作或路徑字面量；必須有實際日誌或 runtime 驗證才能升級。
- **D — 私有 Visual Studio 觀察**：目前分析器已處理的 Output 文字；公開 SDK 不能證明其長期穩定性。

### 1.3 不在本次範圍

- 不以另一個 SDK client 接管 Visual Studio 的 Copilot session。
- 不在 VSIX 加入 SDK runtime 相依性。
- 不把 prompts、responses、tool arguments、token、完整使用者路徑寫入盤查文件。
- 不把測試、examples、bundler 或 generated 檔中的所有字串視為 production 日誌。

## 2. 輸出通道必須分層

```text
Visual Studio Copilot
		│
		├─ VS 私有格式化 / Output pane  ← 目前 VSIX 的主要輸入（D）
		│
		└─ SDK / CLI runtime
			 ├─ SessionEvent（structured event，A）
			 ├─ JSON-RPC request / response / notification（A）
			 ├─ SDK host logger（例如 .NET ILogger，A）
			 ├─ CLI stdout / stderr（A，依 process 實作）
			 ├─ runtime process/file logs（A/B，依設定）
			 └─ session filesystem state（A/B，依 runtime）
```

重要區別：

1. `SessionEvent.type` 是 structured wire discriminator，不是 VS Output keyword。
2. `session.event` 是 RPC notification method，不是應直接搜尋的 Output 字串。
3. SDK logger 的 destination 由 host 決定，不自動等於 Visual Studio Output pane。
4. CLI stdout 主要承載 protocol traffic；stderr、runtime file log 與 VS Output 是不同資料來源。
5. 因此，SDK 公開事件清單可以幫助建立**語義模型**，不能直接產生完整的 VS Output regex whitelist。

## 3. Structured SessionEvent 盤查

### 3.1 權威來源與 envelope

權威來源是 SDK checkout 的 `dotnet/src/Generated/SessionEvents.cs`，只計算 `SessionEvent` base class 的 `JsonDerivedType` block。其他 `JsonDerivedType` block 屬於 permission results、attachments、tool inputs 等 nested unions，不能混入事件總數。

- 實際 `SessionEvent` wire event types：**158**。
- discriminator property：`type`。
- `IgnoreUnrecognizedTypeDiscriminators = true`。
- envelope 欄位：`agentId`、`ephemeral`、`id`、`parentId`、`timestamp`、`type`。

語義注意事項：

- 缺少 `agentId` 通常代表 root/main-agent 或 session-level context；subagent terminal event 不可自動終止 root work。
- `ephemeral = true` 代表 transient event，不會 persisted 到 session event log；不能用 replay 補回。
- `parentId` 是 event chain 關係，不必然是 tool/request correlation ID。
- `id`、`parentId`、`toolCallId`、`requestId` 應分別保存與使用，不可互相猜測替代。

### 3.2 事件家族統計

| Family | 數量 | Family | 數量 |
|---|---:|---|---:|
| `abort` | 1 | `agent` | 1 |
| `assistant` | 18 | `auto_mode_switch` | 2 |
| `capabilities` | 1 | `command` | 3 |
| `commands` | 1 | `elicitation` | 2 |
| `exit_plan_mode` | 2 | `external_tool` | 2 |
| `hook` | 3 | `human_response` | 1 |
| `instruction` | 1 | `mcp_app` | 1 |
| `mcp` | 8 | `model` | 4 |
| `pending_messages` | 1 | `permission` | 8 |
| `prompt` | 1 | `sampling` | 2 |
| `sandbox` | 1 | `session_limits_exhausted` | 2 |
| `session` | 66 | `skill` | 4 |
| `subagent` | 6 | `system` | 2 |
| `tool_search` | 1 | `tool` | 6 |
| `ui` | 1 | `user_input` | 2 |
| `user` | 1 | `workflow` | 3 |
| **合計** | **158** | | |

### 3.3 對狀態追蹤最有價值的事件群

| 事件群 | 可用語義 | 不應直接推論 |
|---|---|---|
| `session.start`、`session.resume`、`session.snapshot_rewind`、`session.truncation` | session 建立、恢復、回捲、歷史截斷 | 單一事件不代表目前 request 已完成 |
| `session.idle`、`session.shutdown`、`session.error` | session 層級的 idle、結束、錯誤訊號 | `idle` 不自動等於 declarative task completion |
| `session.task_complete`、`session.completion_receipt` | 較明確的完成相關訊號，需依 payload 與 request scope 判定 | 不可跨 session 或跨 request 套用 |
| `session.autopilot_stopped` | autopilot request 的停止訊號 | 不一定是 session-wide idle |
| `assistant.turn_start`、`assistant.turn_end`、`assistant.turn_retry`、`assistant.idle` | assistant turn 活動與重試 | turn end 或 assistant idle 單獨出現不代表 root request 完成 |
| `model.call_start`、`model.call_finished`、`model.call_failure` | model call 活動、失敗與 retry 觀察 | model failure 不一定是最終 session failure |
| `tool.execution_start`、`tool.execution_complete`、`tool.execution_progress`、`tool.execution_partial_result`、`tool.shell_output` | tool 活動、進度、部分結果與完成 | tool failure 不自動代表 session failure；late shell output 不可重開 terminal wait |
| `permission.requested`、`permission.completed` | 等待權限與權限結果 | permission denial 不自動代表 session failure |
| `user_input.requested`、`user_input.completed`、`elicitation.requested`、`elicitation.completed` | 等待使用者輸入或 elicitation | 必須依 request/session attribution 處理 |
| `subagent.started`、`subagent.completed`、`subagent.failed` | subagent 生命週期 | subagent terminal event 不可終止 root request |
| `abort`、`agent.interrupted` | 取消或中断訊號 | 需區分 request-owned cancellation 與 session-wide 狀態 |

完整 158 個 wire type 見附錄 A。附錄是事件契約索引，不是建議全部加入 `CopilotEventParser` 的清單。

## 4. JSON-RPC 與 event log 語義

### 4.1 來源與計數限制

RPC 的權威參考是 generated bindings，尤其是：

- `dotnet/src/Generated/Rpc.cs`
- `nodejs/src/generated/rpc.ts`
- `python/copilot/generated/rpc.py`

本次不把舊的 `rpc.json` raw totals 當成最終事實：舊抽取器混雜 request、notification、handler registration 與 hand-written call，且漏抽 .NET generated `SetLocalRpcMethod`。因此，**本文件不引用尚未重新驗證的 609、587、30 或跨語言總數**。

.NET generated code 中可見兩種不同方向：

- 對 runtime 發送 request/notification 的 wrapper。
- `rpc.SetLocalRpcMethod("...", ...)`：註冊 host 端 callback，例如 `providerToken.getToken`、`workflow.execute`、`sessionFs.readFile`、`host.exited`。

方法名、C# 型別名、`InvokeAsync`/`RequestAsync` 方法宣告本身都不是 RPC wire method，不能混計。

### 4.2 與分析器最相關的 methods

| Method | 方向/用途 | 狀態追蹤意義 |
|---|---|---|
| `session.send` | host → runtime，送出訊息 | request 開始的 RPC 語義，不是 Output keyword |
| `session.sendAndWait` | host → runtime，送出並等待 request-owned 結果 | wait 完成不一定是整個 session 的最終狀態 |
| `session.abort` | host → runtime，取消 | 取消 wait 不一定 abort agent work，需看實際 abort 語義 |
| `session.event` | runtime → host notification | structured event 傳遞，不是 VS Output 字串 |
| `session.lifecycle` | local notification handler | lifecycle 通知，不應與 event log read 混淆 |
| `session.eventLog.read` | 讀取 persisted event history | 可用 cursor、batch、long-poll/filter 語義補齊歷史 |
| `session.eventLog.tail` | 取得目前 tail cursor | 不是消費 event stream，也不是完成訊號 |
| `session.eventLog.registerInterest` | 註冊 event interest | 參與 runtime event gating，不代表收到所有歷史 |
| `sessions.readPersistedEvents` | 讀取 persisted session events | 必須處理 cursor 狀態與 journal 邊界 |

### 4.3 Event log 讀取規則

generated Node binding 文件明確描述：

- `EventsAgentScope = "primary" | "all"`；`primary` 與 `all` 的 subagent 收錄範圍不同。
- `EventsReadDirection = "forward" | "backward"`；batch 內事件仍按時間由舊到新排列。
- `EventsCursorStatus = "ok" | "expired"`。
- `expired` 不是成功完成。`session.eventLog.read` 可能回傳剩餘 active history 的 boundary window；`sessions.readPersistedEvents` 則可能回傳 empty terminal page，且不會自動切換 journal generation。
- 完整 persisted snapshot 必須以 `cursorStatus = "ok"` 且 `hasMore = false` 等條件判定，不能把空頁或 expired 當成功。

目前 VSIX 仍讀 Output pane，不直接呼叫這些 RPC；這些規則用於避免把 SDK 語義錯誤映射到文字事件。

## 5. SDK diagnostics 與 process 輸出

### 5.1 候選掃描結果

第二輪靜態掃描得到 **348 個 diagnostic call-site candidates**，不是最終字串 whitelist：

| 來源 | candidates | 備註 |
|---|---:|---|
| .NET | 44 | 全部歸類為 SDK `ILogger` |
| Node.js | 18 | 需區分 host console、process 與其他輸出 |
| Python | 53 | Python logging candidates |
| Go | 58 | 含需排除的 bundler/非 runtime 候選 |
| Rust | 175 | 含 tests、generated 或其他非 runtime 候選 |
| Java | 自動 regex 漏抽 | 已手動確認有 logger、CLI stderr 與 RPC/process diagnostics |

舊 artifact 的 channel 統計為：SDK `ILogger` 44、stderr 19、host console/logger 5、Python logging 53、Go log/logger 27、stdout 31、Rust tracing/log 169。這些數字只描述掃描結果，不代表 VS Output 會出現相同數量的字串。

### 5.2 已確認的診斷例子

.NET SDK logger 的可見模板包括：

- `Starting Copilot client`
- `JsonRpc.InvokeAsync JSON-RPC request finished. Elapsed={Elapsed}, Method={Method}, RequestId={RequestId}, Status={Status}`
- `Failed to parse incoming JSON-RPC message`
- `JSON-RPC read loop ended`

Java 手動確認的類別包括：

- `java.util.logging.Logger`。
- CLI stderr line forwarding，格式含 `[CLI] ...`。
- stderr read errors、CLI process-exit diagnostics。
- JSON-RPC sent/received、reader、method-handling、connection-close diagnostics。

這些診斷適合用於**來源健康度、連線中斷、parse failure 與 process failure**，不應直接當成 session terminal event。

### 5.3 分類規則

| 類別 | 可用方式 | 不可用法 |
|---|---|---|
| SDK host logger | 診斷 client/RPC/process 健康度 | 假定一定出現在 VS Output |
| CLI stderr/process exit | 標記 runtime 不可用或診斷 | 把單行 stderr 當 root request 失敗 |
| runtime file log | 在明確設定與可讀取時作為輔助來源 | 猜測 VS 預設 absolute path |
| tests/examples/generated/bundler | 幫助理解 API 或產生器 | 直接建立 production parser whitelist |

## 6. 路徑、環境變數與 runtime 設定

### 6.1 路徑掃描的限制

`paths.json` 有 **1,540 筆 reference-line candidates**，不是 1,540 個實際路徑。較早抽取版本的 1,906 hits 屬於不同掃描版本，不能合併或比較。

公開 SDK source 不能證明實際 Visual Studio 預設 absolute log path 或 filename。以下只記錄設定名稱、相對語義與用途。

### 6.2 已確認或高度支持的設定

| 設定/路徑 | 用途 | 證據/信心 |
|---|---|---|
| `COPILOT_HOME` | 傳給 spawned runtime 的 SDK base directory | A/B |
| `COPILOT_CLI_PATH` | 外部 CLI/runtime entrypoint | A/B |
| `COPILOT_RUNTIME_PROCESS_FILE_LOGGING=1` | 非 `empty` mode 啟用 runtime process file logging | A/B |
| `COPILOT_DISABLE_KEYTAR=1` | `empty` mode 使用，使 credentials 存在 `COPILOT_HOME` 下而非 process-wide keychain | A/B |
| `SessionFs.SessionStatePath` | session-scoped root，涵蓋 events、workspace、checkpoints、temporary files | A/B |
| `--log-level` | 只有明確設定時傳入，否則由 runtime 使用預設值 | A/B |
| `--headless`、`--no-auto-update` | managed CLI startup arguments | A/B |
| `COPILOT_OTEL_ENABLED` | 開啟 OpenTelemetry 相關行為 | A/B |
| `OTEL_EXPORTER_OTLP_ENDPOINT`、`OTEL_EXPORTER_OTLP_PROTOCOL` | OTLP exporter 設定 | A/B |
| `COPILOT_OTEL_FILE_EXPORTER_PATH`、`COPILOT_OTEL_EXPORTER_TYPE`、`COPILOT_OTEL_SOURCE_NAME` | SDK telemetry exporter 設定 | A/B |
| `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT` | 是否捕捉訊息內容的 telemetry 設定；不應為狀態追蹤而開啟 | A/B |
| `COPILOT_CLI_EXTRACT_DIR`、`COPILOT_CLI_DOWNLOAD_BASE_URL` | Python runtime bundle/cache/download 設定 | A/B |

其他在原始碼或文件中出現的 `~/.copilot`、`logs/process-<timestamp>-<pid>.log`、`--log-dir`、`checkpoints`、`plan.md`、`files`、`permissions.json`、`settings.json`、`config.json`，必須依實際呼叫位置分類；不能單憑字面量推定 VS 的可用輸入。

### 6.3 安全與隱私

路徑與 telemetry 盤查只用來判斷資料來源與診斷可行性。分析器不需要讀取 prompt、response、tool argument 或 credentials，也不應為了取得狀態而開啟訊息內容捕捉。

## 7. 目前 VS Output parser 對照

目前 pipeline：

```text
Output
  → RawLineReader
  → PhaseTracker
  → EventParserV2 / CopilotEventParser
  → AttributionResolver / EventIndex
  → LiveRouter / SessionReducer
  → SnapshotProjector / NotificationCoordinator
```

`CopilotStatusNotifier/Monitoring/CopilotEventParser.cs` 目前處理：

- 可選 `HH:mm:ss:fff` timestamp prefix。
- `[CliBackend Information]`、`[CliBackend Error]`、`[Conversations Information]`。
- session-open、hydrating、restore/resume、reload、replay、silent resume、snapshot rewind、restore truncation。
- `Send start`、`Send complete`、`Send failed/error`、aborting session。
- envelope metadata：`id`、`parent`、`ephemeral`，以及 body event name；`agent` 目前不作為獨立事件欄位保存。
- `(type=...)` wire type 現在會被私下解析，僅用於活動分類，不作為 Output keyword 或新的公開事件欄位。
- `ToolExecutionStart`、`ToolExecutionComplete`、`PermissionRequested`、`PermissionCompleted`、`ask_question`、`debugger_wait`/`WaitUI`。
- `ExitPlanModeRequestedEvent`、`ExitPlanModeCompletedEvent`、`ModelCallFailureEvent`、`AssistantTurnRetryEvent`、`ErrorEvent`、`SessionError`、`SessionIdle`、`AssistantIdleEvent`。
- 已擴充的 progress/activity event 轉為 `ActivityObserved`；其他未知 enveloped line 保留為 `Envelope`。

### 7.1 必須保留的現有行為

- Replay 建立 history，但不觸發 live notifications。
- 無法 attribution 的 events 要 quarantine，不可猜測塞入某個 session。
- Attribution 使用 event IDs、parent chains、`toolCallId`、`requestId`。
- 多 session active priority：`Waiting for permission > Waiting for an answer > Waiting for user action > Working`。
- Terminal priority：`Failed > Cancelled > Succeeded`。
- Source reset/unavailability 清除 projection；silence 不代表 success。
- 單一 send 可包含多個 assistant turns 與 tool calls。
- Tool completion、assistant idle、subagent completion 或 turn end 單獨出現時，不可完成 root request。
- `session.idle` 不自動等於 declarative task completion；`aborted = true` 有獨立語義。
- `session.autopilot_stopped` 只屬於 autopilot request，不一定是 session-wide idle。
- Tool failure 或 permission denial 不自動代表 session failure。
- Late shell output 不可重新開啟 terminal wait，也不可憑空製造新的 completion。

## 8. 差距矩陣與實作狀態

以下是目前可確認的**語義覆蓋差距或待驗證項目**。「未有專用 parser 分支」不等於一定是 bug；未知 enveloped line 可能仍被保留為 `Envelope`，需由 reducer/test 決定是否要提升語義。本次只完成其中 activity/progress 的 bounded change，其他項目仍依表格標示保留。

| 優先 | 觀察/契約 | 目前對照 | 後續動作與驗證 |
|---|---|---|---|
| P0 | `session.task_complete`、`session.completion_receipt` | 目前沒有對應的專用 Output token 分支 | 先從去識別化日誌確認實際文字與 payload scope，再決定是否可作 completion evidence；不可單獨跨 request 完成 |
| P0 | `session.autopilot_stopped` | 目前無專用分支 | 若實際 Output 出現，建立 request-scoped 測試，確認不會誤終止一般 session |
| P0 | `abort`、`agent.interrupted` 與現有 `AbortEvent`/`SessionAborted` | 名稱與層級不完全相同 | 建立取消/中断對照表，區分 request cancellation、agent interruption、session abort |
| P0 | `user_input.*`、`elicitation.*` | 目前主要以 `ask_question`、permission、debugger wait 處理 | 只有在日誌證實有對應輸出時新增等待類別；測試多 session attribution |
| P1 | `tool.execution_partial_result`、`tool.execution_progress`、`tool.shell_output` | **本次已補**：對應 VS 名稱與 wire type 可轉為 `ActivityObserved`；不新增 terminal/wait 規則 | 已由 parser regression tests 與完整套件驗證；late output 的專用語義仍須有實際日誌再擴充 |
| P1 | `subagent.*` | 目前依 envelope/attribution 通用路徑處理 | 補 root/subagent 同時活動測試，確保 subagent terminal 不完成 root |
| P1 | `session.truncation`、`session.shutdown`、`session.warning` | 目前只有 restore truncation 等 VS 私有文字 | 區分歷史截斷、session 結束、警告；不可把 warning 當 failure |
| P1 | `model.call_final_result`、`model.call_start` 等 | **本次已補**：納入 activity 名稱與 wire type 分類；不以單一 model event 判定 root terminal | 已由 parser regression tests 與完整套件驗證 |
| P2 | 其餘 158 event types | 大部分不應成為專用 regex | 維持未知事件保留與診斷統計，只有出現在實際 VS Output 且影響狀態時才提升 |
| P0 | RPC `cursorStatus = expired` | 目前 VSIX 不直接讀 RPC event log | 若未來改用 RPC，必須先實作 cursor recovery；本次不把 RPC 當 Output parser 輸入 |
| P0 | SDK logger/process diagnostics | 目前主要依 VS 私有 prefix | 可作 source health 的補充，不可直接映射 session terminal；需有實際 VS 日誌證據 |

## 9. 後續實作順序與完成條件

1. 以本文件和現有去識別化日誌建立測試案例，先覆蓋 P0 的 completion、cancel、attribution 規則。
2. 只對已觀察且會改變狀態的 Output 形式修改 parser/event contract。
3. 若需要新事件，優先在 envelope/attribution/reducer 增加語義，不新增全域關鍵字掃描。
4. 補 replay、quarantine、多 session、subagent、late event 的 targeted tests。
5. 執行相關測試與 build，並在文件記錄實際驗證結果。
6. 若某項只有 SDK contract、沒有 VS Output 證據，保持「未驗證」，不為了覆蓋 158 個事件而修改 production code。

### 9.1 本次 bounded change 與驗證結果

本次只改善活動觀測，不接管 SDK session、不加入 SDK runtime 相依性，也不新增 completion、cancel、wait 或 notification 規則：

- `CopilotEventParser` 現在可將已盤查的 tool/assistant/model activity 名稱，以及 envelope 中的對應 `(type=...)`，歸為 `ActivityObserved`。
- 新增的 wire type 只留在 parser 內部分類，不保存 prompt、response、tool payload 或其他訊息內容。
- 既有 reducer 對 `ActivityObserved` 只更新 `LastActivity` 並清除 `IdleSince`；未知事件仍保留為 `Envelope`，terminal 與等待優先序不變。
- `CopilotEventParserTests`：**27/27 通過**。
- 全部 `CopilotStatusNotifier.Tests`：**178/178 通過**。
- `CopilotStatusNotifier.csproj`：**建置成功**。

尚未完成的項目不因上述結果而改變：實際 VS 內部版本驗證、`session.task_complete`/`completion_receipt` 的 request-scoped completion、autopilot/user-input/elicitation 的專用語義，以及 subagent/late-output 的額外實證案例。

## 附錄 A：158 個 SessionEvent wire types

以下按 family 分組，保留 SDK 原始大小寫與點號。

```text
abort
agent.interrupted

assistant.fusion_phase_activity
assistant.fusion_phase_completed
assistant.fusion_phase_failed
assistant.fusion_phase_started
assistant.idle
assistant.intent
assistant.message
assistant.message_delta
assistant.message_start
assistant.reasoning
assistant.reasoning_delta
assistant.server_tool_progress
assistant.streaming_delta
assistant.tool_call_delta
assistant.turn_end
assistant.turn_retry
assistant.turn_start
assistant.usage

auto_mode_switch.completed
auto_mode_switch.requested
capabilities.changed
command.completed
command.execute
command.queued
commands.changed
elicitation.completed
elicitation.requested
exit_plan_mode.completed
exit_plan_mode.requested
external_tool.completed
external_tool.requested
hook.end
hook.progress
hook.start
human_response.recorded
instruction.update
mcp_app.tool_call_complete
mcp.headers_refresh_completed
mcp.headers_refresh_required
mcp.oauth_completed
mcp.oauth_recovery_completed
mcp.oauth_required
mcp.prompts.list_changed
mcp.resources.list_changed
mcp.tools.list_changed
model.call_failure
model.call_final_result
model.call_finished
model.call_start
pending_messages.modified
permission.assentDetected
permission.carriedForward
permission.completed
permission.contextualAuthorization
permission.messageAuthorization
permission.messageAuthorizationDegraded
permission.messageAuthorizationRead
permission.requested
prompt_cache_break
sampling.completed
sampling.requested
sandbox.decision
session_limits_exhausted.completed
session_limits_exhausted.requested

session.auto_mode_resolved
session.auto_tier_recommendation
session.auto_tier_switch_failed
session.autopilot_objective_changed
session.autopilot_stopped
session.background_tasks_changed
session.binary_asset
session.canvas.closed
session.canvas.opened
session.canvas.recorded
session.canvas.registry_changed
session.canvas.removed
session.canvas.unavailable
session.compaction_complete
session.compaction_start
session.completion_receipt
session.context_changed
session.context_cleared
session.custom_agents_updated
session.custom_notification
session.error
session.extensions_loaded
session.extensions.attachments_pushed
session.fusion_completed
session.fusion_resolved
session.fusion_route_failed
session.fusion_route_started
session.handoff
session.idle
session.indexed_search
session.info
session.managed_plugin_progress
session.managed_settings_enforced
session.managed_settings_resolved
session.mcp_server_needs_reconnect
session.mcp_server_removed
session.mcp_server_status_changed
session.mcp_server_tools_loaded
session.mcp_servers_loaded
session.mode_changed
session.mode_notice_delivered
session.model_change
session.model_deselected
session.permission_recovery
session.permissions_changed
session.plan_changed
session.quota_observation
session.remote_steerable_changed
session.resume
session.schedule_cancelled
session.schedule_created
session.schedule_rearmed
session.session_limits_changed
session.shutdown
session.skills_loaded
session.snapshot_rewind
session.start
session.task_complete
session.title_changed
session.todos_changed
session.tools_updated
session.truncation
session.usage_checkpoint
session.usage_info
session.warning
session.workspace_file_changed

skill.context_delivered
skill.context_delivered_ref
skill.invoked
skill.invoked_ref
subagent.completed
subagent.configured
subagent.deselected
subagent.failed
subagent.selected
subagent.started
system.message
system.notification
tool_search.activated
tool.execution_complete
tool.execution_partial_result
tool.execution_progress
tool.execution_start
tool.shell_output
tool.user_requested
ui.ephemeral_query
user_input.completed
user_input.requested
user.message
workflow.run_settled
workflow.run_started
workflow.run_updated
```

## 附錄 B：本次使用的盤查 artifacts

以下是 session workspace 的工作資料，不是 VSIX runtime 相依性：

- `sdk-audit-v2/session-events.json`：已限定 `SessionEvent` scope 的 158-event inventory。
- `sdk-audit-v2/diagnostics.json`：348 個 diagnostic candidates，需依本文分類規則使用。
- `sdk-audit-v2/paths.json`：1,540 筆 path/env reference-line candidates。
- `sdk-audit-v2/rpc.json`：舊的 RPC 抽取結果；因 .NET generated RPC 漏抽與方向混雜，**不作為最終計數依據**。
- `sdk-audit-v2/summary.json`：版本、事件家族與候選掃描統計；其中 RPC totals 同樣不作為最終事實。

這些 artifacts 用於追溯分析過程；正式結論以本文標示的證據等級與限制為準。
