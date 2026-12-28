# Copilot Chat 監控先期測試結果

記錄 2026-12-24 以獨立 Probe VSIX 驗證「Visual Studio 內建 Copilot Chat 狀態監控」的結果，包含可行／不可行方案、已執行測試案例、事件語意與後續待測項目。

> 後續 P4 已依本報告完成正式 VSIX 的預設關閉 Harness／MEF Shadow adapter 與自動測試；本報告仍是 Probe 實測紀錄。正式 Shadow 核心 Exp 的 TC-21～TC-23 已通過；TC-24～TC-26 與 P3 真實 DTE／Exp 驗收已於 2026-12-28 暫緩，未驗證項目不得視為通過。目前定義與完成條件請見[架構計畫](copilot-status-architecture-plan.md)。

## 測試環境

| 項目 | 值 |
| --- | --- |
| Visual Studio | 18 Enterprise `18.13.1112.25693` |
| Experimental Instance | `18.0_207fb082Exp` |
| Probe 身分 | `Heresy.CopilotApiProbe` |
| Package GUID | `b2c3d4e5-f6a7-4b8c-9d0e-1f2a3b4c5d6e` |
| 測試時版本 | `0.1.7`～`0.1.9`；`0.1.10` 已建置／安裝，待下次重啟驗證 |
| Probe 原始碼 | `probes/CopilotApiProbe/` |
| Journal | `%LOCALAPPDATA%\CopilotApiProbe\journal-*.jsonl` |
| 主要測試 session | `97fa9a94-ebf0-4c8b-9054-a6577003ceed` |

Probe 與正式擴充套件分離，所有測試皆在 Experimental Instance 進行，未修改正式版監控邏輯。

## 結論摘要

- **可行且建議採用：MEF／Harness backend 監控。** 訂閱內建 Chat 實際使用的 `ICopilotBackend`、`ISessionSource`、`IBackendSession.ChatEvents`，可取得回應、串流、工具、權限確認與 `ask_question` 的結構化事件。
- **不可行：`ICopilotService` 輪詢內建 Chat UI。** 服務可取得，但背景與 UI 執行緒輪詢皆為 `threadCount: 0`、`activeSessionId: null`。
- **不可行：Copilot hooks 監控內建 Chat UI。** hook 註冊問題已排除，API 建立 session 也會觸發 hook；但內建 Chat 使用的 Copilot CLI responder 被列為永遠抑制，因此可見 UI 對話不發 hook。
- **關鍵必要條件：處理 session 替換。** UI 啟用 dehydrate session 後，backend cache 會以同 key 的 `CopilotSdkSession` 取代舊物件；若不重新訂閱，會一直監看空的 `ChatEvents`。
- **狀態判定不可只看單一事件。** 關閉 `ask_question` 卡片時工具 outcome 仍為 `Succeeded`；取消時仍可能出現 `ResponseSummaryEntry`。需綜合 `IsResponding`、confirmation、inline request、tool outcome 與 response summary。

## 方案評估

| 方案 | 內建 Copilot Chat UI | API 建立 session | 判定與原因 |
| --- | --- | --- | --- |
| `ICopilotService` 輪詢 | 不可行 | 部分可行 | `GetThreadsAsync`／`GetActiveChatSessionAsync` 看不到內建 UI；API 建立 session 可由 `GetInteractionsAsync` 取得互動，但仍不出現在 `GetThreadsAsync` |
| Copilot hooks | 不可行 | 可行 | 內建 Chat 的 Copilot CLI responder 被 `AlwaysSuppressedResponderServiceNames` 排除；API session 可觸發 `beforeSessionStart`、`beforeRequest`、`afterResponseEnd` |
| MEF／Harness backend 訂閱 | **可行** | 不適用／非目標 | 與 UI 共用 backend session 與 chat entry 投影，能觀察實際對話、工具與 inline request |
| Output 視窗文字解析 | 現有基準 | 不適用 | 本次未重新評估；在內部 API 失效時仍應保留為 fallback |

### 為何 hooks 看不到內建 Chat

內建 Chat 啟動 `CopilotCli\copilot.exe --headless --stdio`，由 Harness／CLI responder 處理。`CopilotHooksManager.AlwaysSuppressedResponderServiceNames` 明確排除基礎設施 responder（目前即 Copilot CLI responder），因此 hook 註冊成功不等於會收到內建 UI 事件。

### Harness 監控架構

Probe 透過 MEF 匯入：

- `ICopilotBackend`：`Sessions`、`SessionsReady`
- `ISessionSource`：`Sessions`
- `ICopilotBackendService`
- `IBackendSession`：`ChatEvents`、`IsResponding`、`Title`、`LastActivity`、`ContextUsage`
- `IBackendChatEntry` 各衍生型別：使用者訊息、串流文字／reasoning、工具呼叫、確認、response summary、inline request

`CopilotBackendRouter.GetDefault()` 與 Probe 使用相同的 MEF backend 執行個體，因此不是 backend instance 不一致造成漏事件。

## 已執行測試案例

| ID | 案例 | 操作／輸入 | 觀察結果 | 判定 |
| --- | --- | --- | --- | --- |
| TC-01 | Probe 啟動與版本 | 啟動 Exp | `probe.starting`、`service.copilot.acquired` 帶版本；Output 顯示 `ICopilotService acquired. Polling started. Probe v0.1.x` | 通過 |
| TC-02 | `ICopilotService` 背景輪詢 | 內建 Chat 完成對話 | `threadCount: 0`、`activeSessionId: null` | 確認不可見 |
| TC-03 | `ICopilotService` UI 執行緒輪詢 | 同上，改 UI thread | 結果相同，排除 UI-thread affinity 假設 | 確認不可見 |
| TC-04 | Hook brokered service 註冊 | 啟用 hooks | `0.1.3` 出現 `Cannot proffer unregistered service(s)`；補 `HookProbe.pkgdef` 後 `hooks.enabled` | 註冊通過 |
| TC-05 | Hook 觀察內建 Chat | 內建 Chat 對話 | 無 `hook.*` 事件 | 不可行 |
| TC-06 | Headless API session | `StartSessionAsync`＋`SendRequestAsync` | 觸發 `beforeSessionStart`、`beforeRequest`、`afterResponseEnd`；`GetInteractionsAsync` 有 request／response，`Success` | 僅 API session 可行 |
| TC-07 | Harness 服務探索 | 啟動 Probe | 找到 2 backends、2 session sources、1 backend service、327 個歷史 sessions | 通過 |
| TC-08 | Dehydrated session 替換 | 開啟／啟用內建 Chat session | `97fa…` 由 `DehydratedBackendSession` 換成 `CopilotSdkSession`，`replaced: true`、`chatEventCount: 1` | 修正後通過 |
| TC-09 | 基本對話 | 傳送 `test` | `UserMessageEntry`、串流 assistant text、reasoning、`ResponseSummaryEntry`、`IsResponding true→false` | 通過 |
| TC-10 | 自動工具 | `tool_search_tool` | `Pending → Succeeded`，無確認 | 通過 |
| TC-11 | MCP 工具核准 | LookingGlass MCP 工具，按 Allow | `BrokerConfirmationEntry`（4 選項）`Pending → Accepted`；工具 `Pending → Succeeded` | 通過 |
| TC-12 | MCP 工具拒絕 | LookingGlass MCP 工具，按 Reject | confirmation `Pending → Rejected`；工具 `Pending → Failed`；結果 `The user rejected this tool call.` | 通過 |
| TC-13 | 終端機工具確認 | `powershell`，分別核准／拒絕 | `ConfirmationEntry`（2 選項）；狀態與工具 outcome 對應 Accepted／Succeeded、Rejected／Failed | 通過 |
| TC-14 | Allow-all | 切換 allow-all 後重跑 | 5 個工具皆 `Pending → Succeeded`；無 confirmation entry／state | 通過 |
| TC-15 | `ask_question` 作答 | 選擇答案 | `ToolCallEntry(toolName=ask_question)`＋`SdkInlineRequestEntry`；inline `Pending → Answered`；resolution `Accepted`，`content.q0` 為答案；工具 `Succeeded` | 通過 |
| TC-16 | `ask_question` 關閉卡片 | 關閉問題卡、不作答 | inline `Pending → Dismissed`；resolution `Rejected`、無 content；工具 outcome 仍為 `Succeeded` | 通過，但 outcome 不可單獨採信 |
| TC-17 | `ask_question` 取消 | 取消進行中的問題 | inline `Pending → Cancelled`；resolution `Cancelled`、無 confirmationStatus／content；工具 `Abandoned`；`IsResponding=false`；仍有 `ResponseSummaryEntry` | 通過 |
| TC-18 | `ask_question` 回答「請中斷」 | 選擇自訂答案 | inline `Answered`／`Accepted`，`q0="請中斷"`；工具 `Succeeded`；正常完成回應 | 通過 |

### 基本對話事件證據

`journal-20261224-113558.jsonl`（v0.1.8）：

- `harness.session.attached`：`sessionType=...CopilotSdkSession`、`replaced=true`
- `UserMessageEntry`：prompt `test`
- `StreamingAssistantText`、`StreamingReasoningText`
- `ResponseSummaryEntry`：model `Inkling-2-Mini`、17,676 input tokens、177 output tokens
- `harness.session.isResponding`：`true → false`

### Inline request 事件證據

`journal-20261224-114423.jsonl`（v0.1.9）：

- `SdkInlineRequestEntry`：`requestId`、`interactionId`、`isApprovalRequest=false`、`isPreApproved=false`、`itemsPerPage=1`、`fieldCount=1`
- 欄位：`q0`、`CopilotInlineRequestRadioElement`、標題「你希望我接下來做什麼？」、`isRequired=true`
- 作答：`state=Answered`、`confirmationStatus=Accepted`、`content={"q0":"\"結束測試\""}`
- 關閉：`state=Dismissed`、`confirmationStatus=Rejected`、`content=null`
- 取消：`state=Cancelled`、`confirmationStatus=null`、`content=null`

## 重要事件語意

| 目標狀態 | 建議訊號 | 注意事項 |
| --- | --- | --- |
| Working | `IsResponding=true`，或 request／tool 尚在進行 | 工具之間可能短暫無事件，需保留狀態 |
| Waiting for permission | `IBackendChatConfirmation.State=Pending` | MCP 為 `BrokerConfirmationEntry`（4 選項）；終端機為 `ConfirmationEntry`（2 選項） |
| Waiting for an answer | `IHarnessInlineRequest.State=Pending` | `ask_question` 不是 `IBackendChatUserInput`，而是 tool call＋`SdkInlineRequestEntry` |
| Answered | inline `State=Answered`、resolution `Accepted`、有 `content` | 答案在 `CopilotInlineRequestResult.Content`，值目前為 JSON 編碼字串 |
| Dismissed | inline `State=Dismissed`、resolution `Rejected`、無 content | 工具 outcome 可能仍是 `Succeeded`，不可視為已回答 |
| Cancelled | inline `State=Cancelled`；工具可能 `Abandoned` | 仍可能有 `ResponseSummaryEntry`，不可單獨以 summary 判定成功；一般 Stop 在正式 MEF Shadow 尚無可用 abort 訊號，`IsResponding=false` 不可單獨視為取消 |
| Tool succeeded／failed | `ToolCallEntry.Outcome` | 關閉問題卡時 `Succeeded` 語意不等於使用者完成回答；工具 `Failed` 也不等同回合 `Failed`，agent 可能恢復或最終成功 |
| Response completed | `IsResponding=false`＋response summary＋無 pending confirmation／inline request | 需搭配其他訊號排除取消與等待狀態 |

## 已知問題與風險

1. **內部 API 穩定性**：Harness 契約未公開承諾穩定，升級 VS／Copilot 後需重新驗證型別、事件順序與語意。
2. **Session 替換**：必須處理同 key `Update`，釋放舊訂閱並改訂新 `CopilotSdkSession`；否則 `ChatEvents` 永遠為空。
3. **歷史 session 噪音**：啟動時可列舉數百個 sessions，需依 active／visible／last activity 等條件過濾，不可全部視為正在監控的 UI。
4. **Null progress**：`ask_question` 會送出 null `CopilotProgress`，造成 Probe `harness.observer.next.failed`（`NullReferenceException`）。`0.1.10` 已加 null guard，待重啟驗證。
5. **答案編碼**：`Resolution.Result.Content` 的值含 JSON 引號（例如 `"\"結束測試\""`），正式顯示前需正規化。
6. **UI 對應尚未完成**：目前能監控 backend session，但尚未建立「哪個 Chat 視窗／分頁正在顯示」的完整對應。
7. **Tools 選單缺失**：Probe 的 `Tools → Copilot API Probe` 選單仍未出現，原因未明；不影響 journal 與 Harness 監控，列為低優先度問題。
8. **Journal 敏感性**：journal 含 prompt／工具參數／結果預覽，僅供本機診斷，不應直接外傳。
9. **一般回應取消缺少 Shadow 訊號（暫緩）**：`c.log`／`cn.log` 交叉驗證顯示 CLI Backend 已有 `Send cancellation observed`／`AbortEvent`，Primary 正確進入 `Cancelled`；正式 MEF Shadow 僅收到 responding start／activity／stop，沒有 abort observation，可能停留 Busy 後才收斂 Idle，且沒有 `ShadowTerminal`。P4 暫不修正、不驗收此狀態；未來若確認 MEF 無穩定取消訊號，評估自 Shadow 能力與差異比較移除 `Cancelled`。
10. **歷史 Chat hydration replay 誤報（已修正，TC-23 複測通過）**：TC-23 開啟舊 Chat 時，Copilot 先建立新的 `CopilotSdkSession`，再非同步重播 54 個 persisted events；原 `_isInitialReplay` 只涵蓋同步 `ChatEvents.Connect` snapshot，導致舊回應、工具與權限被當成 live，短暫產生 `Busy/1`。正式 source 現以 `IBackendSessionHistoryReadiness.EnsureHistoryReadyAsync` 作為 replay／live 邊界，就緒後才訂閱；`IsReplayed` 工具呼叫整段略過，confirmation／user-input 初始狀態只接受 `Pending`。transcript／dehydrated legacy session 不等待啟用，避免永久輪詢。2026-12-28 最新 `ms1.log`／`ms2.log` 複測確認 gate `waiting`／`ready` 後重播 76 個 persisted events，期間無 `ShadowDiff`；真實送出仍正常，最終回到 `Idle/0/False`。resume 時的 permission observation 未建立 active turn、未改變 Shadow 狀態，列為非 gating 註記。

## 建置與安裝

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe' `
  'E:\VSCopilotStatus\probes\CopilotApiProbe\CopilotApiProbe.csproj' `
  -p:Configuration=Debug -p:DeployExtension=false

& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\Common7\IDE\VSIXInstaller.exe' `
  /rootSuffix:Exp /quiet `
  'E:\VSCopilotStatus\probes\CopilotApiProbe\bin\Debug\vs18_12\CopilotApiProbe.vsix'
```

- 必須使用 Visual Studio MSBuild，不要用 `dotnet build`。
- VSIXInstaller 為非同步；安裝後需等待並檢查 Exp 擴充目錄中的 manifest 版本。
- 啟動流程變更需重新啟動 Exp；Hot Reload 不足以重跑 `AsyncPackage.StartAsync`。

## 後續補測案例與現況

| ID | 案例 | 目的 | 目前結果 |
| --- | --- | --- | --- |
| TC-19 | 一般回應按 Stop／取消 | 建立非 `ask_question` 的取消狀態與終止事件序列 | **已知限制，P4 暫緩。** Probe 已有 `IsResponding=true→false` 且無 `ResponseSummaryEntry` 的中斷序列；`ask_question` 取消則為 inline `Cancelled`、工具 `Abandoned`，仍可能出現 summary。正式 Shadow 交叉驗證確認 MEF source 沒有 abort observation，僅最終收斂 Idle；Primary 仍正確 `Cancelled`。 |
| TC-20 | 工具執行失敗 | 確認工具失敗不會被誤判為回合失敗 | **跳過（語意排除）。** 權限拒絕造成工具 `Failed` 已驗證，但 agent 的一般工具失敗可能重試、改用其他工具或繼續回答，最終仍成功；工具 outcome 不等同回合終態。P4 不獨立補測，僅保留觀察與防誤報原則。 |
| TC-21 | 並行 sessions | 驗證 session／interaction／toolCall 關聯不互相污染 | **正式 Shadow 通過。** 兩組實際重疊的 CLI／Shadow session：`f5167b76`／`0a7fdad8`（8 次工具，6 成功、2 次 `ask_question` 失敗）與 `205e7d7c`／`85c9cd13`（11 次工具皆成功）均正確 `Succeeded`，工具與狀態關聯未跨 session 污染。最終 `Busy/1` 來自較早取消的 `37721e79`／`e38c22db`（TC-19），不是並行 session。 |
| TC-22 | 關閉／重開 Chat 視窗 | 驗證訂閱釋放、重建與 session 替換 | **正式 Shadow 通過（reopen／session 替換）；訂閱釋放／重建未觸發。** `ChatHelpWindow opened` 後建立新 CLI `efc31d47`，Shadow 立即發現 `fe783787`；舊 `a6b632f1` 在 reopen 後無殘留事件，兩輪皆 `Succeeded`，最終 `Idle/0/False`。reopen 時沒有 `HarnessShadowStatus Reset`，source 維持 `Available`，故未覆蓋釋放後重新訂閱分支。 |
| TC-23 | 冷啟動、尚未開啟 Chat、歷史 hydration replay | 確認無 Chat 時不誤判，且舊事件不被視為 live | **通過（2026-12-28 複測）。** 冷啟動／未開 Chat 期間無 `ShadowDiff`、responding／terminal 或持續錯誤。舊版曾因 54 個 persisted events 於 `ms2.log:361` 誤報 `Busy/1`；加入 history-readiness gate、`IsReplayed` 工具過濾與 `Pending`-only 初始狀態後，最新 `ms1.log`／`ms2.log` 顯示 76 個 persisted events replay 期間無 `ShadowDiff`，真實送出仍正常，最終 `Idle/0/False`。resume permission observation 不影響狀態，列為非 gating 註記。 |
| TC-24 | 登入／登出 | 確認 backend／session 失效與恢復策略 | **本階段跳過／未驗證。** 明確不驗證未登入狀態；logout→login round-trip 亦未執行。 |
| TC-25 | 停用／卸載 Probe | 確認訂閱與 hook 註冊清理 | **本階段跳過／未驗證。** 自動 dispose／generation 測試不宣稱真實 VS 停用／卸載清理已通過。 |
| TC-26 | 長時間／多回合 soak test | 檢查漏事件、重複事件、記憶體與訂閱累積 | **本階段跳過／未驗證。** 未執行完整或 shortened soak，不作長時間資源累積結論；正式 adapter 未來仍需檢查 entry tap 的強參考保留與訂閱累積。 |
| TC-27 | VS／Copilot 更新後回歸 | 驗證內部契約與事件語意未漂移 | 尚未驗證；待 VS／Copilot 更新後執行。 |

## 後續建議

1. 核心 P4 Exp 驗證已依 TC-21～TC-23 收斂；TC-24～TC-26 與 P3 真實 DTE／Exp 驗收於 2026-12-28 暫緩，TC-27 待 VS／Copilot 更新後回歸。P4 能力覆蓋、漏失／誤報、失效恢復與效能門檻已依此範圍回填，未驗證項目不得視為通過。P5 其後由使用者明確覆寫 gate 啟動實驗性實作，但 P3／TC-24～TC-26 仍未通過，P5 實機完成條件亦未滿足。
2. 若未來恢復驗證，以 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW=1` 啟動正式 VSIX，重複相同案例並比對 Shadow 診斷與 Output Primary；Probe 結果不得直接視為正式 adapter 驗收。
3. 依「重要事件語意」定義正式狀態機，所有終態都需明確的進入條件與逾時 fallback。
4. P4 正式實作放在獨立、唯讀的 Harness／MEF adapter 後面，僅接 Shadow；保留 Output Primary／fallback，偵測 MEF 契約或訂閱失效時只降級 Shadow 健康狀態。
5. 補上 session 與可見 Chat 視窗的對應，再決定多 session 聚合與通知策略。
6. P5 實驗性 Primary 可在 VS 內建選項 `copilotStatus.primarySource` 選 Harness 啟用，預設仍為 Output；設定變更即時生效。Harness Primary 啟動失敗或 `Unavailable` 會自動回退 Output；切換／回退的 Exp 實機驗證完成前，不得宣稱 P5 穩定或更改預設來源。
6. 測試完成後清理 `api-probe-types.txt`、`build.log`、`msbuild-diag.log`、`preprocessed.xml` 等暫存產物。