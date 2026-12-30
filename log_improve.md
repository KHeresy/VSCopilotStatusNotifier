# log_pattern 測試整改進度

更新日期：2026-12-24

## 結論

目前**不適合直接移除**寫在程式內的模擬 log 測試，但可以開始分階段收斂。

`log_pattern` 已適合承擔「真實 log → parser → attribution → state machine」的端到端回歸；程式內測試仍應負責精確時間邊界、狀態機 API 語意、output source 行為與 notification 行為。

建議方向是：**補齊 replay 斷言與缺少的情境，再刪除已被完全涵蓋的重複流程測試**，而不是全面以 `log_pattern` 取代程式內測試。

## 目前狀態

- `log_pattern/scenarios.json` 共有 33 個情境。
- Log replay 測試共 34 個：33 個情境測試加上 `ScenarioSet_IsValid`。
- 完整測試共 247 個，全部通過。
- 已補上六個合成 dummy log：
  - `SendFailed`
  - 多 active session 下的 quarantine
  - replay terminal isolation
  - rewind 單一 session 隔離
  - reload 後新 root 綁定
  - denial 5 秒窗口外的 `AbortEvent`
- 上述變更已提交於 `cb6bc39 Add synthetic log replay scenarios for coverage gaps`。

## 測試定位與取代評估

| 測試類別 | 是否適合改由 log_pattern 取代 | 原因 |
|---|---|---|
| `CopilotEventParserTests` | 否 | 驗證 regex、malformed input、負向案例與 event metadata；回放只檢查最終狀態，無法取代。 |
| `CopilotStateMachineTests` 的直接事件測試 | 否 | 需要精確控制 foreground/background、poll、tick、acknowledge、reset、terminal 次數與時間邊界。 |
| Output source／adapter 基礎設施測試 | 否 | 初始 attach、truncation、等長 replacement、pane reconnect、CRLF/idle poll、COM／subscriber exception 都不是目前靜態 log replay 能模擬的。 |
| Notification／toast 測試 | 否 | 目前 replay harness 沒有接 `CopilotNotificationCoordinator`，無法驗證 toast 次數與順序。 |
| 純 log 流程整合測試 | 可逐步收斂 | 最適合改由 `log_pattern` 承擔，但必須先確認所有斷言都有等價涵蓋。 |

## 候選測試與目前缺口

以下測試與 `log_pattern` 已有部分重疊，但目前仍不建議直接刪除。

| 程式內測試 | 現有 log_pattern 涵蓋 | 尚缺的驗證 |
|---|---|---|
| `Poll_AskUserQuestionFlow_RaisesWaitingForAnswerAndClearsOnToolComplete` | `question-04`、`question-05` 涵蓋等待與回答 | 最後的 `Send complete → Succeeded`，以及 monitor attached／log errors 斷言 |
| `Poll_ToolShellOutputContainingUserInputRequested_DoesNotRaiseWaitingForAnswer` | parser 負向測試已涵蓋主要 spoofing 風險 | 尚無對應的端到端 log 情境 |
| `Poll_ToolWaitCategoriesFlowThroughCoreAndRestoreLowerPriorityWaits` | `debugger-02`、`debugger-03` 涵蓋大部分 activity 流程 | `ToolWaitKind` metadata，以及完整的低優先權 wait 還原順序 |
| `OutputAdapter_ReplayDoesNotNotifyAndLiveCompletionIsNotDuplicated` | `session-06` 涵蓋 replay 狀態隔離與最終 `Succeeded` | replay 不發 toast、live completion 只發一次 |
| `OutputAdapter_AutoApprovedRawPermissionSplitAcrossPolls_DoesNotShowWaiting` | `permission-01` 涵蓋不出現 `WaitingForPermission` | toast 序列 |
| `OutputAdapter_ManualReadPermissionPending_ShowsWaitingPermission` | `permission-02`、`permission-03` 涵蓋等待與核准 | toast 序列 |
| `ErrorLogSequence_EndsInFailed` | `error-02`、`error-03` 涵蓋失敗路徑 | foreground 與 `HasUnacknowledgedTerminal` |
| `RealLogLikeSequence_IsolatesReplayRewindAndTrailingActiveSession` | `session-06`、`session-07`、`session-08` 分別涵蓋 replay、rewind、reload | 組合情境、trailing active session、history count 與 11 分鐘 tick |
| `AskUserQuestion_IsAttributedToItsOwnSessionThroughParentChain` | `question-04`、`question-05` 涵蓋單 session ask_user | 跨 session parent-chain 歸屬與 per-session terminal 驗證 |

## 建議整改進度

### Phase 1：補齊缺少的 log 情境

- [ ] ask_user 回答後接 `Send complete`，驗證最後進入 `Succeeded`。
- [ ] Tool shell output 內含 `UserInputRequestedEvent` 字串，驗證不會誤入 `WaitingForAnswer`。
- [ ] wait priority 還原：`WaitingForAction → WaitingForAnswer → WaitingForAction → Busy`。
- [ ] 跨 session ask_user parent-chain 歸屬。
- [ ] 視需要保留一個 replay／rewind／reload 組合情境，驗證元件交互作用。

### Phase 2：擴充 replay 斷言能力

- [ ] 支援預期 terminal 次數或完整 terminal 序列，避免只用 `perSession` 的「至少存在一筆」斷言。
- [ ] 支援預期 active session count。
- [ ] 支援 per-scenario `isForeground`，目前只有 defaults 層級且固定為 `false`。
- [ ] 將 notification outputs 納入 replay 驗證；必要時接入 recording dispatcher。
- [ ] 保留 output source mutation 測試在獨立 harness，不強行塞入靜態 log replay。

`LogReplayHarness` 目前已收集 `Outputs` 與 `Terminals`，因此 terminal／notification 相關斷言可優先擴充。

### Phase 3：移除已被完全涵蓋的重複測試

- [ ] 為每支準備移除的程式內測試建立「測試 → scenario／斷言」對照。
- [ ] 確認 scenario 已涵蓋該測試所有重要斷言，而非只涵蓋最終 activity。
- [ ] 先移除純 log-flow integration tests。
- [ ] 保留 parser、state machine 邊界、output source 基礎設施與 notification 測試。
- [ ] 每次移除後執行完整測試套件。

## 完成定義

整併完成時應同時滿足：

- 每支被移除的測試都有明確的替代 scenario 與斷言對照。
- 沒有因改用 replay 而失去 foreground/background、精確時間、terminal 次數、toast 或 source reset 等驗證。
- `log_pattern` 繼續作為真實 log 與合成邊界案例的主要端到端回歸。
- 程式內測試繼續覆蓋 replay 不適合表達的確定性邊界與基礎設施行為。
- 完整測試套件全部通過。
