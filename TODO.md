# TODO

- [x] 評估個別工作列預覽顯示 Copilot 狀態文字的可行性（**不適用**）
  - 目前評估 `SetThumbnailTooltip` 沒有明確的視覺變化，因此不採用此方案。

## Phase 3 重新評估（2026-12-21，程式修正已完成，實機驗收待完成）

- [x] **高：Output 截斷／清空後的 DTE offset 契約。** `CopilotOutputMonitor.ResetReader()` 改用符合 `EditPoint.MoveToAbsoluteOffset` 契約的 1-based 起點；fake `TextDocument` 同步改為 1-based、轉換讀取範圍並拒絕非法 offset。已加入截斷後第一批新事件的回歸測試；真實 DTE 的清空／截斷行為仍待 Experimental Instance 驗證。
- [x] **中：同批事件的 transition 發布例外會略過後續事件。** `CopilotSourceCoordinator` 現在逐事件處理並逐訂閱者隔離發布例外；第一筆發布失敗時，後續事件仍更新核心，終態通知仍只產生一次，失敗會寫入來源日誌。
- [x] **中：來源狀態回呼與 I/O 例外邊界未完全分離。** Available／Reset／Unavailable 統一在來源 I/O `try/catch` 外發布，並逐一隔離狀態訂閱者例外；已補三種狀態及多訂閱者回歸測試，訂閱者的 `COMException` 不會再被誤判為來源失效。
- [x] **設計債：State Core 生命週期責任分散。** `CopilotSourceCoordinator` 現在統一持有並操作 State Core 的 BeginPoll、Process、Tick、snapshot、terminal acknowledgement、reset 與 Dispose；Output adapter 只處理來源事件／健康，Controller 不再直接操作核心。
- [ ] 在 Visual Studio Experimental Instance 以真實 DTE 驗證 Output 清空／截斷後第一批事件、CRLF 換行、快速清空／寫回、重連及狀態回呼例外邊界。

## Phase 3 二次審查（2026-12-21，程式修正已完成，實機驗收待完成）

- [x] **中：Output 清空後快速寫回可能漏讀。** `CopilotOutputMonitor` 以已讀尾端最多 256 個 DTE offset 位置的 FNV-1a 雜湊與起始／結束 offset 作為錨點；即使文件尾端未縮短，也會比對已讀內容是否被替換。等長及變長替換案例在錨點內容改變時均先發布 Reset，下一次 Poll 才讀取首批新事件；已加入回歸測試。錨點不是完整文件版本機制，真實 DTE 行為仍沿用上方 Experimental Instance 待辦。
- [x] **低：回呼中 Stop／Start 後仍向後續訂閱者發布舊世代資料。** `CopilotSourceCoordinator` 在每位 transition／status 訂閱者呼叫前重新檢查 generation；舊世代不再傳給後續訂閱者，新世代回呼仍正常發布。
- [x] **低：Adapter 單一訂閱者例外可能阻斷 Coordinator。** `CopilotOutputSourceAdapter` 的 EventsReceived／StatusChanged 改為逐訂閱者隔離例外並記錄日誌，避免診斷訂閱者影響同層其他訂閱者。
- [x] 修正 Controller 仍稱 Adapter 清除 projection 的過時註解，改為 Coordinator。

## Phase 3 三次審查（2026-12-21，程式修正已完成，實機驗收待完成）

- [x] **高：錨點混用 DTE offset 與 .NET 字串長度。** `CopilotOutputMonitor` 改以 DTE 起始／結束 offset 保存錨點，並對實際 DTE 範圍文字計算雜湊，不再以 `string.Length` 反推 DTE 起點。fake `TextDocument` 模擬 CRLF 等 newline sequence 只佔一個 DTE offset；新增連續 CRLF 追加與 idle poll 不 Reset、不重播事件的回歸測試。
- [x] **低：Adapter 直接訂閱者仍可能收到舊世代回呼。** EventsReceived／StatusChanged 在每位訂閱者呼叫前重新檢查 generation；回呼中 Stop／Start／Dispose 後，後續訂閱者不再收到舊世代資料，並補上重新 attach 後新世代事件／狀態測試。

- [ ] 評估使用 `WM_SETICON` 修改 Visual Studio 圖示
- [ ] 加入聲音通知設定
  - 提供開啟或關閉 Copilot 狀態聲音通知的選項。
- [ ] 在 Visual Studio instance 關閉時清除其未處理的系統通知，避免誤觸後開啟新的 Visual Studio。
  - 為每次啟動的 instance 指定唯一通知群組，關閉時只清除該群組，不影響其他 instance；處理通知發送與清除的競態，以及既有未分組通知。
  - 考慮當機或強制結束後的殘留通知：點擊時確認原 instance 是否仍存在，避免啟動新 instance，並評估後續清理方式。
  - 在 Visual Studio Experimental Instance 驗證正常關閉、多 instance、通知發送期間關閉及異常結束後的行為。
- [ ] 在 Visual Studio Experimental Instance 驗證系統通知顯示、重複抑制、點選通知及擴充套件卸載清理。
- [ ] 在 Visual Studio Experimental Instance 逐一驗證 WaitingForPermission、權限拒絕、取消、失敗與背景完成行為。
- [ ] 在 Visual Studio Experimental Instance 驗證工作列閃爍：背景等待會閃爍、切回前景會停止、背景失敗只閃爍 3 次，以及來源重設／卸載會停止。
- [x] 確認回答 `ask_question` 後等待狀態會清除，並驗證多個重疊 session。
- [x] 驗證多個 Visual Studio 視窗共用工作列群組時的 Overlay 歸屬。
- [ ] 判斷 `chatMode`、`conversationMode`、`agentMode` 是否足以區分 Chat 與 Agent。
- [ ] 清理暫存檢查腳本與截圖。
- [ ] 確認實際 `GitHub Copilot` Output pane 是否會輸出 `[Conversations Information] [ask_question] Questions asked for session <guid>`；若不會，`WaitingForAnswer` 目前無法被觸發（`ToolExecutionStart name=ask_question` 只會建立非 waiting 狀態）。
- [ ] 在 Visual Studio Experimental Instance 驗證實際 `debugger_wait`／`WaitUI`、同類及不同類等待重疊與解除後的通知行為；已實作範圍和限制見[架構計畫](doc/copilot-status-architecture-plan.md#p2-後續同類事件與通知的擴充性已實作實機驗收待完成)。

## 驗證注意事項

- 2026-12-21：Phase 3 第一輪修正後完整 Release 測試為 **167 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Phase 3 第二輪修正後完整 Release 測試為 **173 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Phase 3 第三輪修正後完整 Release 測試為 **176 passed、0 failed、0 skipped**；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。
- 2026-12-21：Visual Studio Experimental Instance 初步測試正確；上述各通知通道、等待情境與多視窗項目仍待逐一驗收。
- 實驗 Visual Studio 的 `GitHub Copilot` Output pane 會記錄目前 Copilot CLI Agent 自己的工具呼叫。即使建立新 session，驗證工具仍可能寫入同一個 Output 來源，造成 Output 快速膨脹、狀態機收到驗證工具本身產生的事件，難以區分 Chat、Agent 與驗證工具造成的狀態變化。驗證時應使用受控 session，避免驗證工具污染 Output。
