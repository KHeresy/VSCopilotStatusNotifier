# 變更記錄

本檔案記錄本專案的重要變更。

格式依據 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.1.0/)，
版本編號遵循 [語意化版本](https://semver.org/lang/zh-TW/)。

## [Unreleased]

### 新增

- 在 VSIX manifest 加入專案連結（`MoreInfo`）：https://github.com/KHeresy/VSCopilotStatusNotifier
- 透過 `.vsextension/string-resources.json` 將設定中繼資料當地語系化。

### 變更

- Waiting for an answer 與 Waiting for permission 的前景預設通知改為啟用工作列閃爍、停用系統通知。
- 工作列閃爍改用 `FLASHW_ALL`，同時閃爍工作列按鈕與視窗標題列。
- 預設通知文件改為單一表格，以「前景／背景」表示，並納入系統通知。
- 將 `status.md` 內容併入 README、TODO 與設計文件後移除 `status.md`。
- 在 README 加入實驗執行個體的疑難排解說明。
- README 的實驗執行個體安裝步驟改用 `vswhere` 自動偵測 Visual Studio 安裝路徑。

### 修正

- 從通知啟動 Visual Studio 時不再取消最大化或改變視窗大小；僅在視窗最小化時才還原。
- 修正所有建置警告：CEE0027（設定字串當地語系化）、CS8632（可為 Null 的註釋）、VSTHRD010（UI 執行緒存取）、VSTHRD001（執行緒切換）、VSTHRD110（未觀察的 awaitable）與 VSSDK007（`ThreadHelper.JoinableTaskFactory.RunAsync`）。

## [0.1.5] - 2026-12-18

### 新增

- 初始版本。
- 監看 GitHub Copilot Output 視窗，並在 Visual Studio 工作列按鈕顯示 Copilot 活動狀態。
- 各狀態的工作列 Overlay 圖示：Working、Waiting for an answer、Waiting for permission、Succeeded、Cancelled、Failed；Idle 清除 Overlay。
- 需要留意的狀態會閃爍工作列：等待回答或權限時持續閃爍，其他啟用的狀態閃爍三次。
- Waiting for an answer、Waiting for permission 與 Failed 的 Windows 系統通知。
- Unified Settings 選項頁（**工具 > 選項 > Copilot Status Notifier**），包含 **Foreground notifications** 與 **Background notifications** 兩張表，可依狀態分別切換 Taskbar icon、Taskbar flash 與 System notification。
- **Debug information** 設定，可記錄詳細診斷資訊。
- **Copilot Status Notifier** Output 類別，供查看診斷資訊。
- 擴充套件圖示與 VSIX 中繼資料（顯示名稱、描述、標籤、授權）。
