# Copilot Status Notifier for Visual Studio

Copilot Status Notifier for Visual Studio 是一個 Visual Studio 擴充套件（VSIX），會監看 **GitHub Copilot** Output 視窗中的輸出，並將辨識到的 Copilot 活動狀態顯示在 Visual Studio 工作列按鈕上。狀態透過工作列 Overlay 圖示呈現；當背景等待使用者處理或發生失敗時，也會使用 Windows 工作列閃爍及系統通知提醒。

## 功能

| Copilot 狀態 | 工作列 Overlay | 工作列閃爍 |
|---|---|---|
| 處理中 | 忙碌圖示 | 無 |
| 等待回答 | 問號圖示 | Visual Studio 在背景時持續閃爍；回到前景或等待結束時停止 |
| 等待權限核准 | 核准圖示 | Visual Studio 在背景時持續閃爍；回到前景或等待結束時停止 |
| 成功／取消 | 完成圖示 | 無 |
| 失敗 | 警告圖示 | Visual Studio 在背景時閃爍三次 |
| 閒置 | 清除 Overlay | 無 |

Visual Studio 在前景時，終止狀態會短暫顯示（約一秒）；在背景時則保留，直到 Visual Studio 回到前景。
擴充套件也會在 Visual Studio 的 Output 視窗新增 **Copilot Status** 類別，供查看診斷資訊。

## 系統需求

- Windows 10 或更新版本，且已啟用此應用程式的系統通知
- Visual Studio 2026，版本 18.12 或更新版本
- GitHub Copilot 擴充套件及其 **GitHub Copilot** Output 類別
- 若要從原始碼建置，需安裝 Visual Studio SDK／MSBuild

## 安裝

使用 Visual Studio 擴充功能安裝程式安裝建置產生的 VSIX：

```text
bin\Release\vs18_12\CopilotStatus.vsix
```

擴充套件會在 Visual Studio 中自動啟動。若要查看診斷資訊，請開啟 **檢視 > 輸出**，並選取 **Copilot Status**。

### 在 Exp 測試 Unified Settings

0.1.4 版使用 Unified Settings 的 `ObjectArray` 表格做為通知設定來源。

1. 只關閉 **實驗執行個體（Experimental Instance）**，一般 Visual Studio 執行個體不必關閉。
2. 在存放庫根目錄的 Developer PowerShell 建置 Release VSIX：

   ```powershell
   MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
   ```

3. 將 VSIX 安裝到 Exp 設定檔。若 Visual Studio 安裝於不同版本或路徑，請調整 `$vsInstall`：

   ```powershell
   $vsInstall = "$env:ProgramFiles\Microsoft Visual Studio\18\Enterprise"
   $vsixPath = (Resolve-Path .\bin\Release\vs18_12\CopilotStatus.vsix).Path
   & "$vsInstall\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp $vsixPath
   if ($LASTEXITCODE -ne 0) { throw "VSIX 安裝失敗：$LASTEXITCODE" }
   ```

4. 確認所有實驗執行個體都已關閉後，更新 Exp 設定。此命令通常不會開啟 IDE 視窗；請等候命令執行完畢：

   ```powershell
   & "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp /UpdateConfiguration
   ```

5. 在另一個 PowerShell 視窗啟動 Exp：

   ```powershell
   & "$vsInstall\Common7\IDE\devenv.exe" /RootSuffix Exp
   ```

6. 在 **工具 > 選項**開啟 **Copilot Status > Notifications**。確認七種固定狀態皆顯示、通知核取方塊可變更，且變更會保存並影響後續通知；列不可新增、移除或重新命名。

若找不到設定類別，先到 **延伸模組 > 管理延伸模組 > 已安裝**確認版本為 0.1.4 且已啟用。Exp 診斷記錄位於 `%APPDATA%\Microsoft\VisualStudio\<Exp instance>\ActivityLog.xml`。

## 建置與測試

在已安裝 Visual Studio SDK 的 Developer PowerShell 中執行以下命令建置方案：

```powershell
MSBuild.exe .\CopilotStatusNotifier.slnx /restore /p:Configuration=Release /v:minimal /nologo
```

執行單元測試：

```powershell
vstest.console.exe .\tests\CopilotStatus.Tests\bin\Release\net48\CopilotStatus.Tests.dll
```

建置完成後，VSIX 位於 `bin\Release\vs18_12\CopilotStatus.vsix`。

## 運作方式

1. 擴充套件增量讀取 GitHub Copilot Output 類別中新追加的文字，不會切換目前選取的 Output 類別。
2. 辨識已觀察到的 Copilot 工作生命週期與等待事件，並追蹤工作階段及相關工具呼叫。
3. 更新 Visual Studio 工作列 Overlay，並在適當情況下透過 Windows API 要求工作列按鈕閃爍。

Copilot Output 事件格式並非文件化且穩定的公開 API。若 Visual Studio 或 GitHub Copilot 改變輸出格式，事件解析器可能需要更新。當來源不可用或被重設時，擴充套件會清除追蹤狀態，不會因為一段時間沒有新輸出就推定工作成功。

## 隱私與限制

擴充套件會監看本機 Visual Studio Output，不會刻意保存或記錄提示詞、回答、工具參數或原始 Output 行。診斷類別記錄事件類型、活動狀態變更、縮短的關聯識別碼，以及工作列請求或錯誤。

工作列 Overlay 與閃爍效果會受 Windows 工作列行為影響；多個 Visual Studio 視窗群組在一起時，顯示位置可能較難預測。目前程式與單元測試已涵蓋閃爍政策，但最新閃爍版本尚未在 Visual Studio 實驗執行個體完成實機測試。最新驗證狀態請參閱 [status.md](status.md)，設計細節請參閱 [CopilotStatus.md](CopilotStatus.md)。
