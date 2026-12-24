# 開發

[English](DEVELOPMENT.md) | [繁體中文](DEVELOPMENT_TW.md)

Copilot Status Notifier for Visual Studio 的建置、測試、偵錯與實驗環境操作說明。安裝與使用方式請參閱 [README_TW.md](../README_TW.md)。

## 系統需求

- Windows 10 或更新版本
- Visual Studio 2026，版本 18.12 或更新版本
- Visual Studio SDK／MSBuild
- GitHub Copilot 擴充套件及其 **GitHub Copilot** Output 類別（手動測試時需要）

## 建置與測試

在已安裝 Visual Studio SDK 的 Developer PowerShell 中執行以下命令建置方案：

```powershell
MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
```

執行單元測試：

```powershell
vstest.console.exe .\tests\CopilotStatusNotifier.Tests\bin\Release\net48\CopilotStatusNotifier.Tests.dll
```

建置完成後，VSIX 位於 `CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix`。

GitHub Actions 流程位於 `.github/workflows/build.yml`，會在推送與 Pull Request 時建置並測試方案，也支援手動執行，並將 VSIX 上傳為 workflow artifact。推送符合 `vMAJOR.MINOR.PATCH` 格式（例如 `v1.2.3`）的 tag 時，流程會將 tag 版本套用至 VSIX，並在建置與測試成功後建立附有 VSIX 的 GitHub Release 草稿。檢查草稿內容並手動正式發布後，流程才會透過 GitHub OIDC trusted publishing，將該 Release 的 VSIX 發佈到 Visual Studio Marketplace。請在 `Heresy` publisher 設定信任政策，授權此 repository 與 `.github/workflows/build.yml`；不需要 Marketplace PAT secret。每次發佈請使用新版本號。

## NuGet 套件與 VSIX 組件版本

> **維護原則：不要更新 NuGet 套件，也不要使用「更新所有 NuGet 套件」。** 目前版本需配合 Visual Studio 18.12／VSSDK 的組件繫結；任意升級可能讓 VSIX 在執行期載入失敗。

主 VSIX 專案曾直接參考 `System.Text.Json 11.0.1`，使組件要求 `System.Text.Json, Version=11.0.0.1`。VS 18.12 的 `devenv.exe.config` 只將 `0.0.0.0-10.0.0.14` 重新導向至內建的 `10.0.0.14`，因此解析 `debugger_wait` 的 JSON 時會擲回 `FileNotFoundException`。

目前的修正與限制如下：

- 主 VSIX 專案不要直接加入 `System.Text.Json` 的 `PackageReference`；讓 `Microsoft.VisualStudio.Sdk` 解析相容版本（目前為 `10.0.10`）。
- 測試專案固定使用 `System.Text.Json 10.0.10`，與 VSIX 的編譯參考一致；不要單獨升級。
- 不要將主擴充套件使用的 `System.Text.Json.dll` 私有部署進 VSIX，也不要修改 `devenv.exe.config` 或硬編碼 `10.0.0.14`。
- VSIX 內的 `Notifications/System.Text.Json.dll` 屬於 self-contained ToastHelper，是正常內容，不是主擴充套件的私有組件。

若未來必須更新套件，需先確認新版 VSSDK／VS 支援的版本與 binding redirect，再同步調整主專案、測試與文件，並在 Experimental Instance 實測 `debugger_wait` 的 `WaitUI` 流程；不可只更新單一專案。

## 專案結構

- `CopilotStatusNotifier/` — 主要 VSIX 專案
  - `Hosting/` — Package、Controller、記錄與設定整合
  - `Monitoring/` — Output 監看、事件解析、歷史匯入與來源健康狀態
  - `State/` — 事件／State Core 合約、歸屬、階段追蹤與狀態機
  - `Notifications/` — 通知政策、協調、dispatch 與 Toast 整合
  - `Shell/` — 工作列、Overlay、Windows 原生 API 與 Visual Studio 視窗整合
- `CopilotStatusNotifierToastHelper/` — Windows 系統通知 helper
- `Deployment/` — Visual Studio Marketplace 發佈 manifest 與 overview
- `tests/CopilotStatusNotifier.Tests/` — 單元測試
- `CopilotStatusNotifier/CopilotStatusNotifier.md` — 設計細節與驗證狀態
- `TODO.md` — 尚未完成的驗證項目

專案檔已逐一列出 `Compile` 項目（`EnableDefaultItems` 已停用）。新增 `.cs` 檔案時，請同時加入對應的 `.csproj`；SDK-style 專案不支援 `.csproj.filters`。這些資料夾只分類實體檔案，所有既有類別仍維持 `CopilotStatusNotifier` namespace。

## 架構

```text
GitHub Copilot Output pane
        │
        ▼
RawLineReader ── offset / sequence / timestamp / sourceId
        │
        ▼
PhaseTracker ── Live / Replay(scope=session) / Reload
        │
        ▼
EventParserV2 ── eventId / parentId / sessionId? / kind / payload / origin
        │
        ▼
AttributionResolver ◄── EventIndex（eventId、parentId、toolCallId、requestId）
        │
        ├── LiveRouter ──► SessionReducer（每個 session 一個）
        │                        │
        │                        ▼
        │                  SessionRegistry
        │                        │
        │              ┌─────────┴─────────┐
        │              ▼                   ▼
        │       SnapshotProjector   NotificationCoordinator
        │              │                   │
        │              ▼                   ▼
        │       Overlay / Flash        Toast
        │
        └── HistoryImporter（重播事件只建立歷史，不觸發通知）
```

此架構將事件解析、session 歸屬、狀態縮減與呈現分開，實作對應為 `CopilotEventParser`、`CopilotEventPhaseTracker`、`CopilotAttributionResolver`／`CopilotEventIndex`、`CopilotStateMachine`、`CopilotHistoryImporter` 與 `CopilotStatusNotifierController`。通知政策由 `CopilotNotificationPolicy` 與 `CopilotToastCoordinator` 產生計畫，`CopilotNotificationCoordinator` 再透過 `ICopilotNotificationDispatcher` 呼叫既有 Overlay、Flash、Toast 平台控制器；測試可用 fake dispatcher 取代 Visual Studio／Windows 元件。事件會依明確 session id、tool/request 對應及 `parentId` 事件鏈歸屬到 session；無法歸屬的事件先進入 quarantine，不會直接猜測，並透過診斷事件記錄。重播事件只建立歷史，不影響即時狀態與通知；rewind 會重置被回溯的 session。

P2 新增明確的 State Core 邊界，包含 `CopilotStateCoreEvent`、`CopilotStateCoreTick`、`CopilotStateCoreTransition` 與 `ICopilotStateCore`。`CopilotStateCoreAdapter` 包住既有 `CopilotStateMachine`；Controller 從此邊界取得 snapshot 與有序的 diagnostic／terminal outputs，再在狀態縮減外發布這些輸出。通知 dispatch 仍由 P1 coordinator 負責，核心合約不依賴通知或 VS SDK。`CopilotStateCoreParityTests` 使用固定時鐘，比對舊／新入口在 replay、quarantine、等待、多 session 終態、timeout、reset 與 session reuse 的結果。

P3 將 Output 來源封裝為 `CopilotOutputSourceAdapter`，由 `CopilotSourceCoordinator` 管理 Start／Stop／Poll、Primary／Shadow 路由與 generation。Coordinator 在事件進入 State Core 前驗證 generation；舊 generation 或 Shadow 事件不會更新正式狀態，來源 status 也經同一路由。reset／unavailable 清除 projection 但不產生終態，重連從目前 Output 尾端開始，避免 backlog 重播。Controller 只處理目前 Primary 的 transition／status，通知政策與派送仍在通知層；卸載時 adapter 解除 monitor 訂閱並釋放 State Core。目前 Shadow 僅提供隔離契約，尚未接入替代來源或差異比較。

多 session 呈現使用單一聚合狀態，不在 session 之間輪播圖示：有 active session 時，工作列依 Waiting for permission > Waiting for an answer > Waiting for user action > Working 顯示；只有終態 session 時，依 Failed > Cancelled > Succeeded 顯示。終態系統通知則在每個 session 進入終態時獨立發出，避免聚合優先序遮蔽其他 session 的結果。

## 偵錯與診斷

擴充套件會在 Visual Studio 的 Output 視窗新增 **Copilot Status Notifier** 類別，供查看診斷資訊。

請開啟 **工具 > 選項 > Copilot Status Notifier**，切換最底下的 **Debug information**。此設定預設為關閉，變更後不需重新啟動 Visual Studio。

- **關閉：** 僅記錄簡要的監看／來源狀態、活動狀態變更、通知結果與錯誤。
- **開啟：** 另外記錄解析出的事件類型、實際通知設定與決策、工作列 API 請求、通知 helper 啟動資訊、目標 PID／HWND、組件內容與完整例外詳細資料。

Copilot Output 事件格式並非文件化且穩定的公開 API。若 Visual Studio 或 GitHub Copilot 改變輸出格式，事件解析器可能需要更新。當來源不可用或被重設時，擴充套件會清除追蹤狀態，不會因為一段時間沒有新輸出就推定工作成功。

## 在 Visual Studio 實驗環境測試

Visual Studio 可以透過 `/RootSuffix` 來建立獨立的測試環境，詳細說明請參考[官方文件](https://learn.microsoft.com/zh-tw/visualstudio/extensibility/the-experimental-instance)。

### 在實驗環境安裝

以下範例會使用 `vswhere` 自動找出 Visual Studio 18 的安裝路徑，並將 VSIX 安裝到 `Exp` 實驗設定檔。若同時安裝多個 Visual Studio 18 版本，`-latest` 會選最新版，也可自行指定 `$vsInstall`。操作前先關閉所有 Exp 執行個體；一般 Visual Studio 執行個體不必關閉。

```powershell
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsInstall = & $vswhere -latest -products * -version "[18.0,19.0)" -requires Microsoft.Component.MSBuild -property installationPath
$vsixPath = (Resolve-Path .\CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix).Path
```

若 Exp 中已安裝此擴充套件，請先解除安裝，再安裝新版：

```powershell
& "$vsInstall\Common7\IDE\VSIXInstaller.exe" /uninstall:Heresy.CopilotStatusNotifier /rootSuffix:Exp
```

接著安裝 VSIX：

```powershell
& "$vsInstall\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp $vsixPath
```

### 啟動實驗環境

```powershell
& "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp /UpdateConfiguration
& "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp
```

若重新安裝 VSIX 後 ActivityLog 出現舊 DLL 路徑或 `CreateInstance failed`，請先關閉所有 Exp 執行個體，執行 `devenv.exe /RootSuffix Exp /UpdateConfiguration` 後再啟動 Exp。Exp 的 ActivityLog 位於 `%APPDATA%\Microsoft\VisualStudio\18.0_<build>Exp\ActivityLog.xml`，已安裝的擴充套件位於 `%LOCALAPPDATA%\Microsoft\VisualStudio\18.0_<build>Exp\Extensions\`。

## 驗證注意事項

工作列 Overlay 與閃爍效果會受 Windows 工作列行為影響；多個 Visual Studio 視窗群組在一起時，顯示位置可能較難預測。目前程式與單元測試已涵蓋閃爍政策，但最新閃爍版本尚未在 Visual Studio 實驗執行個體完成實機測試。

設計細節請參閱 [CopilotStatusNotifier.md](../CopilotStatusNotifier/CopilotStatusNotifier.md)，尚未完成的驗證項目（包含多個重疊 session 行為）請參閱 [TODO.md](../TODO.md)。
