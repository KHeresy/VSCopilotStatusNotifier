# TODO

- [ ] 評估個別工作列預覽顯示 Copilot 狀態文字的可行性
  - 確認能否將 Copilot 狀態正確對應至各預覽視窗，並評估使用 `SetThumbnailTooltip` 的方式。
- [ ] 加入聲音通知設定
  - 提供開啟或關閉 Copilot 狀態聲音通知的選項。
- [ ] 在 Visual Studio Experimental Instance 驗證系統通知顯示、重複抑制、點選通知及擴充套件卸載清理。
- [ ] 在 Visual Studio Experimental Instance 逐一驗證 WaitingForPermission、權限拒絕、取消、失敗與背景完成行為。
- [ ] 在 Visual Studio Experimental Instance 驗證工作列閃爍：背景等待會閃爍、切回前景會停止、背景失敗只閃爍 3 次，以及來源重設／卸載會停止。
- [ ] 確認回答 `ask_question` 後等待狀態會清除，並驗證多個重疊 session。
- [ ] 驗證多個 Visual Studio 視窗共用工作列群組時的 Overlay 歸屬。
- [ ] 判斷 `chatMode`、`conversationMode`、`agentMode` 是否足以區分 Chat 與 Agent。
- [ ] 清理暫存檢查腳本與截圖。
- [x] 多 session 交錯時，無 session id 的事件（`ModelCallFailureEvent`、`AssistantTurnRetryEvent`、`SessionErrorEvent`、`SessionIdle`、`AssistantIdleEvent`、`AbortEvent`、`ExitPlanMode*`）改以明確 session、事件 `[id=... parent=...]` 鏈及 tool/request 對應歸屬；無法歸屬時隔離（quarantine）並記錄診斷，不猜測、不套用所有 active session，也不靜默忽略。
- [x] 隔離 `[restore] replaying` 的歷史重播事件：重播期間只交給 `HistoryImporter` 記錄，不驅動 live 狀態與通知，直到達到持久事件數或遇到 reload／silent resume／新 `Send start`／rewind。
- [x] 處理 `SessionSnapshotRewindEvent`／`Snapshot rewind removed ...`／`Restore truncated ...`，對該 session 執行狀態重置與對應清除，不影響其他 session。
- [x] 加入「只有 `Send start`、沒有 `Send complete`／`Send failed`」的 60 秒 send liveness 收斂機制，避免 session 一直維持 active 直到 30 分鐘 stale timeout。
- [x] 修正 `AssistantIdleEvent`／`SessionIdle` 在多 session 下的歸屬：abort 後已 finalize 的 session 之 idle 事件依事件鏈只影響原 session，不再錯記到另一個 active session。
- [x] 調整 `AcknowledgeTerminal()`：前景改以 `AcknowledgeTerminal(now, minimumAge)` 依終態時間逐筆清除；terminal 通知改由 per-session `TerminalReached` 發出，overlay 保留 Failed > Cancelled > Succeeded 聚合優先序。
- [ ] 確認實際 `GitHub Copilot` Output pane 是否會輸出 `[Conversations Information] [ask_question] Questions asked for session <guid>`；若不會，`WaitingForAnswer` 目前無法被觸發（`ToolExecutionStart name=ask_question` 只會建立非 waiting 狀態）。
- [x] 以 `multi-session.log` 的行 269–1156（重播）、1210–1300（雙 session 重試交錯、abort、rewind）、3986–4029（缺少完成事件與尾端重試）的行為建立狀態機回歸測試，涵蓋於 `CopilotMultiSessionTests.cs`。

## 驗證注意事項

- 實驗 Visual Studio 的 `GitHub Copilot` Output pane 會記錄目前 Copilot CLI Agent 自己的工具呼叫。即使建立新 session，驗證工具仍可能寫入同一個 Output 來源，造成 Output 快速膨脹、狀態機收到驗證工具本身產生的事件，難以區分 Chat、Agent 與驗證工具造成的狀態變化。驗證時應使用受控 session，避免驗證工具污染 Output。
