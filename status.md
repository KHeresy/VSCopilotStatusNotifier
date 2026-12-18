# Copilot Status Notifier for Visual Studio 現況整理

更新時間：2026-12-18

## 目標

開發 Visual Studio 2026 VSIX，增量讀取 `GitHub Copilot` Output pane，推斷 Chat／Agent 活動與等待使用者輸入的狀態，並透過 Windows `ITaskbarList3.SetOverlayIcon` 更新 Visual Studio 工作列圖示。

## 最新變更

- 通知設定改為兩張 Unified Settings ObjectArray 表格：**Foreground notifications**（`copilotStatus.notificationsForeground`）與 **Background notifications**（`copilotStatus.notificationsBackground`），各自針對七種 Copilot 狀態提供 **Taskbar icon**、**Taskbar flash**、**System notification** 三個開關；**Debug information** 移至選項頁最底下（`Order = 3`）。
- 工作列圖示、閃爍與系統通知改為依目前前景／背景與狀態分別套用設定；停用工作列圖示時清除 Overlay。閃爍政策改為接受 `flashEnabled`：等待回答／權限持續閃爍，其他啟用狀態閃爍 3 次且同一狀態期間只閃一次。
- 最新 VSIX 建置成功，69 項單元測試全部通過。
- 修正工作列 Overlay／閃爍完全失效：擴充套件在 VS 啟動初期（背景自動載入）就呼叫 `IVsUIShell.GetDialogOwnerHwnd` 取得 HWND，當時主視窗尚未建立，取得的是稍後即被銷毀的過渡視窗（例如啟動畫面）。後續 `SetOverlayIcon`／`FlashWindowEx` 都對已不存在的 HWND 呼叫，COM 仍回傳成功，因此日誌顯示 `succeeded` 但畫面沒有反應；`IsVisualStudioForeground()` 也永遠為 false。
- 新增 `VisualStudioWindowProvider`：每次需要時才解析 HWND，並以 `IsWindow`／`IsWindowVisible`／`GetAncestor(GA_ROOT)` 驗證快取是否仍可用；失效時重新解析（`Process.MainWindowHandle` → `IVsUIShell.GetDialogOwnerHwnd`）。
- `TaskbarOverlayController`、`TaskbarAttentionController`、`CopilotToastNotificationController` 改為接受 `Func<IntPtr>`，不再快取單一 HWND；Overlay 在 HWND 變更時會自動重新套用。
- 啟用 Debug information 時會記錄 `Visual Studio window resolved; HWND=...`，方便確認實際目標視窗。
- 已改為 **Visual Studio 在前景時也更新工作列圖示**。
- 原本狀態機在前景完成時會立即清除終端狀態；現在前景的成功、取消、失敗也會先顯示，約 1 秒後由 Controller 清除。
- 背景終端狀態仍保留到切回該 VS。
- 診斷訊息寫入 Visual Studio `ActivityLog.xml` 與專用 Output 類別；預設僅記錄簡要狀態、通知結果與錯誤。
- 新增 **Debug information** 設定（`copilotStatus.debugInformation`，預設關閉）；啟用後即時記錄解析事件、有效通知設定與決策、工作列 API、helper 啟動資訊、PID／HWND、組件內容及完整例外詳細資料。
- 修正 `ITaskbarList3` 的 IID，並修正 `SetOverlayIcon` 前的 COM vtable 宣告；`SetTabProperties` 屬於 `ITaskbarList4`，不再錯置於 `ITaskbarList3`。
- 修正 Exp 擴充 metadata 指向已不存在的舊 DLL 資料夾所造成的套件載入錯誤；重新整理設定後，目前 Exp 可正常載入。
- 新增工作列閃爍：背景等待回答／權限時持續閃爍至前景或等待解除，背景失敗閃爍 3 次；Busy、成功、取消及前景不閃爍。
- 閃爍與 Overlay 使用獨立控制器；來源重設、來源不可用及卸載時會停止閃爍。
- VSIX 封裝已確認包含通知 helper、Windows App SDK 相依檔及預設為 `false` 的 Debug information 設定註冊。
- 使用者已在 Exp 中人工冒煙測試，回報工作列圖示與狀態行為感覺正常；閃爍功能尚未完成 Exp 實機驗證。

## 目前結論

**核心開發、建置、單元測試、VSIX 安裝及 Exp 人工冒煙測試已完成；主要 Overlay 流程已驗證可用。工作列閃爍已完成程式整合與單元測試，但尚未完成 Exp 實機驗證。**

目前已觀察到 `Monitor started`、Output 附加、`SendStarted`、Busy／WaitingForAnswer／Succeeded 狀態切換，以及 `SetOverlayIcon succeeded`。這代表先前的 COM `InvalidCastException` 與套件載入路徑問題已排除；但尚未把取消、失敗、權限拒絕、背景完成、多 VS 視窗及閃爍情境逐一驗收。

## 已完成項目

- 建立 VSIX 專案、manifest、package、Output 監控、事件 Parser、狀態機、工作列 Overlay 控制器與圖示工廠。
- 支援狀態：
  - Busy
  - WaitingForAnswer
  - WaitingForPermission
  - Succeeded
  - Cancelled
  - Failed
- 前景完成顯示約 1 秒後清除；背景完成保留至 VS 重新成為前景。
- Visual Studio `ActivityLog.xml` 會記錄啟動、Output 附加、解析事件、狀態變更、取消、Overlay 與閃爍請求及錯誤。
- 新增 `TaskbarAttentionPolicy` 與 `TaskbarAttentionController`，使用 `FlashWindowEx` 控制工作列按鈕閃爍。
- Output 監控從目前尾端開始，使用絕對字元 offset 增量讀取。
- 每次最多讀取 128 KiB，超過 4096 字元的行會丟棄，來源截斷時重置。
- `ask_question` 完成事件已支援真實 VS 的無 envelope 格式：
  - `[CliBackend Information] tool result: name=ask_question ...`
- MSBuild Release 建置成功。
- 69 項單元測試全部通過。
- VSIX 已安裝至 `18.0_207fb082Exp`；本次閃爍版本已產生新的 VSIX，但尚未重新安裝驗證。
- ActivityLog 曾確認 `CopilotStatusNotifierPackage` 載入成功；目前 Exp 的 `Copilot Status Notifier` pane 也能正常產生診斷記錄。
- 修正版已實際回報 `SetOverlayIcon succeeded`，不再出現先前的 `InvalidCastException`。

## 系統通知

- 已加入隨 VSIX 封裝的 self-contained Windows App SDK helper，以 Windows 系統通知提醒使用者選取的 Copilot 狀態。
- 通知設定使用 Unified Settings 的兩張 ObjectArray 表格做為唯一來源：**Foreground notifications**（`copilotStatus.notificationsForeground`）與 **Background notifications**（`copilotStatus.notificationsBackground`）。每張表有七列（Idle、Working、Waiting for an answer、Waiting for permission、Succeeded、Cancelled、Failed），每列可分別啟用 **Taskbar icon**、**Taskbar flash**、**System notification**；列不可新增、移除或重新命名。
- 設定變更會由 Visual Studio 保存並即時套用；舊式 Options 頁已移除，舊頁既有值不會自動遷移，新表格使用既定預設值（除了 Idle 以外皆啟用工作列圖示；等待回答、等待權限及失敗啟用系統通知；工作列閃爍僅在背景對這三種狀態啟用）。
- 工作列圖示、閃爍與系統通知皆依目前 Visual Studio 在前景或背景，套用對應表格中該狀態的設定；停用工作列圖示時會清除 Overlay。
- 系統通知會顯示當下的 Visual Studio 視窗標題以辨識來源。
- 通知不包含 Copilot 對話內容；點選通知會嘗試喚回發出通知的 Visual Studio 執行個體，若該執行個體已關閉才會啟動新的 Visual Studio。
- 擴充套件卸載時會要求 helper 清除系統通知註冊。
- 建置與封裝檢查已通過；VSIX 內含 self-contained helper 執行檔及相依檔。
- 0.1.2 已安裝至 Exp；啟動記錄確認 `version=0.1.2`，Exp 套件註冊已指向新版 DLL。
- Exp 實測狀態轉為 `WaitingForAnswer` 後，記錄到 `Toast notification submitted; state=WaitingForAnswer.`，代表 helper 已成功將通知提交給 Windows App Notifications。
- 已調整通知啟動參數，加入來源 Visual Studio 的 PID 與 HWND；點擊時會驗證視窗所屬程序後還原並嘗試切至前景。此修正建置與單元測試通過，尚待 Exp 點擊實測。
- 尚未以畫面確認通知是否實際彈出；視窗標題呈現、點擊通知及卸載清理仍待實測。
- ObjectArray 通知設定整合已加入政策映射與錯誤資料測試；建置與 Exp 實測待本次驗證。

## 建置與測試

建置：

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe' E:\VSCopilotStatus\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
```

測試：

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe' E:\VSCopilotStatus\tests\CopilotStatusNotifier.Tests\bin\Release\net48\CopilotStatusNotifier.Tests.dll
```

VSIX 輸出：

```text
E:\VSCopilotStatus\CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix
```

## 目前環境

- 實驗 VS 使用 `/RootSuffix Exp` 啟動；PID、HWND 與工作列按鈕位置會隨每次啟動改變，不作為固定設定。
- 實驗 ActivityLog：`C:\Users\Heresy\AppData\Roaming\Microsoft\VisualStudio\18.0_207fb082Exp\ActivityLog.xml`
- Exp 擴充根目錄：`C:\Users\Heresy\AppData\Local\Microsoft\VisualStudio\18.0_207fb082Exp\Extensions\`
- Package GUID：`732836f9-9687-4a1e-aa98-b04a19a1c823`
- 診斷 Output 類別：`Copilot Status Notifier`

注意：VSIX 重裝後資料夾名稱可能改變。若 ActivityLog 出現舊 DLL 路徑或 `CreateInstance failed`，先關閉所有 Exp 實例，再執行：

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\Common7\IDE\devenv.exe' /RootSuffix Exp /updateConfiguration
```

重新啟動後，先確認 `Copilot Status Notifier` pane 有啟動記錄，再進行 Copilot 操作。

## 最新實機驗證

已依要求建立新的 Copilot 工作階段，未繼續使用舊 session，並完成：

1. 建立新 session。
2. 信任工作區一次。
3. 成功送出提示詞。
4. 收到真實事件：
   - `Send start`
   - `AssistantTurnStart`
   - `ToolExecutionStart name=powershell`
   - `PermissionRequested`
5. UI 出現「允許(A)／拒絕(D)」。
6. 已按下「允許」，命令完成。

這次流程實際進入 Agent 工具執行與權限等待，不是單純 Chat 回覆，因此不能視為純 Chat 驗證。

## Overlay 驗證結果

- 修正版 Exp 的 `Copilot Status Notifier` pane 已觀察到：
  - `Monitor started`
  - `GitHub Copilot Output attached`
  - `Event=SendStarted`
  - `Overlay state=Busy`
  - `Overlay state=WaitingForAnswer`
  - `Overlay state=Succeeded`
  - 多次 `SetOverlayIcon succeeded`
- 使用者已在 Exp 中人工測試，回報目前感覺正常。
- 先前的 `InvalidCastException; HRESULT=0x80004002` 已排除；根因是 `ITaskbarList3` IID 錯誤，且 vtable 中誤插入屬於 `ITaskbarList4` 的 `SetTabProperties`。
- 工作列按鈕沒有可可靠讀取 Overlay 的 UIA 子元素，因此後續仍以實際畫面與診斷記錄交叉確認，不只依賴 UIA 或截圖像素比較。
- 多個 VS 視窗共用工作列群組時，仍需另外確認 Overlay 顯示在哪一個視窗／按鈕上。
- 0.1.5 曾回報 Overlay 完全失效；日誌中的 `Visual Studio HWND=0xFE20BE` 已不是有效視窗（`IsWindow` 為 false），實際主視窗為另一個 HWND。已改為延遲解析並重新驗證 HWND，待重新安裝後實測。

## 重要干擾

實驗 VS 的 `GitHub Copilot` Output pane 會記錄目前 Copilot CLI Agent 自己的工具呼叫。即使建立新 session，驗證命令仍可能寫入同一個 Output 來源，造成：

- Output 快速膨脹，最近約 2.2 MB。
- 狀態機收到驗證工具本身產生的事件。
- 難以區分 Chat、Agent 與驗證工具造成的狀態變化。

## 尚未完成

- 逐一確認 WaitingForPermission、權限拒絕、取消、失敗與背景完成行為。
- 在 Exp 實機確認背景等待會閃爍、切回前景會停止、背景失敗只閃爍 3 次，以及來源重設／卸載會停止。
- 確認回答 `ask_question` 後等待狀態會清除，並驗證多個重疊 session。
- 驗證多個 VS 視窗共用工作列群組時的 Overlay 歸屬。
- 判斷 `chatMode`、`conversationMode`、`agentMode` 是否足以區分 Chat 與 Agent。
- 清理暫存檢查腳本與截圖。

## 下一步建議

1. 重新安裝本次 VSIX，並以新的受控 Copilot session 測試權限核准／拒絕、`ask_question` 回答、取消與失敗，避免驗證工具本身污染 Output。
2. 分別在 VS 前景與背景觀察終態圖示及閃爍，確認前景約 1 秒清除、背景保留至切回，且等待與失敗的閃爍規則正確。
3. 若未來再次出現「有狀態記錄但畫面不變」，優先檢查 HWND 與工作列群組，不要先修改事件 Parser。
4. 完成完整驗收後，再清理 `C:\Users\Heresy\AppData\Local\Temp` 下的工具與圖片。

## 暫存工具

- `copilot-output-inspect.ps1`：讀取 Output pane 與事件。
- `copilot-chat-send.ps1`：以 UI Automation／剪貼簿送出 Copilot 提示詞。
- `uia-inspect.ps1`：檢查 UI Automation 樹。
- `rot-list.ps1`：列舉 ROT DTE moniker。
- `taskbar-inspect.ps1`、`taskbar-button-dump.ps1`：檢查工作列按鈕。
- `capture-region.ps1`：擷取工作列區域。
- `taskbar-idle.png`、`perm.png`、`after-perm.png`：目前截圖。
- `frames\`：先前擷取的畫面。

以上暫存工具位於 `C:\Users\Heresy\AppData\Local\Temp`。