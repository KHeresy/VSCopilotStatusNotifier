# Copilot Status Notifier for Visual Studio

Copilot Status Notifier for Visual Studio 是一個 Visual Studio 擴充套件（VSIX），會監看 **GitHub Copilot** Output 視窗中的輸出，並將辨識到的 Copilot 活動狀態顯示在 Visual Studio 工作列按鈕上。狀態透過工作列 Overlay 圖示呈現；當背景等待使用者處理或發生失敗時，也會使用 Windows 工作列閃爍及系統通知提醒。每種通知方式都可以在前景／背景兩張表中，依 Copilot 狀態分別啟用或停用。

## 功能

### 預設通知

預設值與 **工具 > 選項 > Copilot Status Notifier** 中的表格相同。表格中的值以「前景／背景」表示。

| Copilot 狀態 | Taskbar icon | Taskbar flash | System notification |
|---|---|---|---|
| Working | 是／是 | 否／否 | 否／否 |
| Waiting for an answer | 是／是 | 是／是 | 否／是 |
| Waiting for permission | 是／是 | 是／是 | 否／是 |
| Succeeded | 是／是 | 否／否 | 否／否 |
| Cancelled | 是／是 | 否／否 | 否／否 |
| Failed | 是／是 | 否／是 | 是／是 |

說明：
- 工作列圖示：Working 顯示忙碌圖示、Waiting for an answer 顯示問號、Waiting for permission 顯示橘色三角形驚嘆號、Succeeded 顯示綠色勾號、Cancelled 顯示灰色橫線、Failed 顯示紅色圓形驚嘆號；Idle 清除 Overlay。
- 工作列閃爍：等待回答或權限時持續閃爍，其他啟用的狀態閃爍三次。

Visual Studio 在前景時，終止狀態會短暫顯示（約一秒）；在背景時則保留，直到 Visual Studio 回到前景。

擴充套件也會在 Visual Studio 的 Output 視窗新增 **Copilot Status Notifier** 類別，供查看診斷資訊。

### 通知設定

請開啟 **工具 > 選項 > Copilot Status Notifier** 設定通知。選項頁包含兩張表，分別控制 Visual Studio 在前景與背景時的行為：

- **Foreground notifications**（前景通知）
- **Background notifications**（背景通知）

每張表各有六列，對應可設定的 Copilot 狀態（Working、Waiting for an answer、Waiting for permission、Succeeded、Cancelled、Failed），並提供三種通知方式。Idle（沒有進行中的 Copilot 工作）不在表中；它一律清除工作列 Overlay，且不會閃爍或發出系統通知。

| 欄位 | 效果 |
|---|---|
| Taskbar icon | 在 Visual Studio 工作列按鈕顯示該狀態的 Overlay 圖示 |
| Taskbar flash | 閃爍工作列按鈕與視窗標題列：等待回答或權限時持續閃爍，其他啟用的狀態閃爍三次 |
| System notification | 顯示 Windows 系統通知 |

列不可新增、移除或重新命名。變更後不需重新啟動 Visual Studio 即可生效。預設值與上方[預設通知](#預設通知)表格相同。

### 診斷日誌

請開啟 **工具 > 選項 > Copilot Status Notifier**，切換最底下的 **Debug information**。此設定預設為關閉，變更後不需重新啟動 Visual Studio。

- **關閉：** 僅記錄簡要的監看／來源狀態、活動狀態變更、通知結果與錯誤。
- **開啟：** 另外記錄解析出的事件類型、實際通知設定與決策、工作列 API 請求、通知 helper 啟動資訊、目標 PID／HWND、組件內容與完整例外詳細資料。

## 系統需求

- Windows 10 或更新版本，且已啟用此應用程式的系統通知
- Visual Studio 2026，版本 18.12 或更新版本
- GitHub Copilot 擴充套件及其 **GitHub Copilot** Output 類別
- 若要從原始碼建置，需安裝 Visual Studio SDK／MSBuild

## 運作方式

1. 擴充套件增量讀取 GitHub Copilot Output 類別中新追加的文字，不會切換目前選取的 Output 類別。
2. 辨識已觀察到的 Copilot 工作生命週期與等待事件，並追蹤工作階段及相關工具呼叫。
3. 更新 Visual Studio 工作列 Overlay，並在適當情況下透過 Windows API 要求工作列按鈕與標題列閃爍。

Copilot Output 事件格式並非文件化且穩定的公開 API。若 Visual Studio 或 GitHub Copilot 改變輸出格式，事件解析器可能需要更新。當來源不可用或被重設時，擴充套件會清除追蹤狀態，不會因為一段時間沒有新輸出就推定工作成功。

## 建置與測試

在已安裝 Visual Studio SDK 的 Developer PowerShell 中執行以下命令建置方案：

```powershell
MSBuild.exe .\CopilotStatusNotifier.slnx /p:Configuration=Release /v:minimal /nologo
```

執行單元測試：

```powershell
vstest.console.exe .\tests\CopilotStatusNotifier.Tests\bin\Release\net48\CopilotStatusNotifier.Tests.dll
```

建置完成後，VSIX 位於 `CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix`。

## 安裝

使用 Visual Studio 擴充功能安裝程式安裝建置產生的 VSIX：

```text
CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix
```

擴充套件會在 Visual Studio 中自動啟動。若要查看診斷資訊，請開啟 **檢視 > 輸出**，並選取 **Copilot Status Notifier**。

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

## 隱私與限制

擴充套件會監看本機 Visual Studio Output；即使啟用 **Debug information**，也不會刻意保存或記錄提示詞、回答、工具參數或原始 Output 行。詳細診斷會記錄事件類型、縮短的關聯識別碼、設定與通知決策、工作列請求、處理程序／視窗識別碼及錯誤。

工作列 Overlay 與閃爍效果會受 Windows 工作列行為影響；多個 Visual Studio 視窗群組在一起時，顯示位置可能較難預測。目前程式與單元測試已涵蓋閃爍政策，但最新閃爍版本尚未在 Visual Studio 實驗執行個體完成實機測試。設計細節與驗證狀態請參閱 [CopilotStatusNotifier.md](CopilotStatusNotifier/CopilotStatusNotifier.md)，尚未完成的驗證項目請參閱 [TODO.md](TODO.md)。
