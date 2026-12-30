<p align="center">
  <a href="https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier">
    <img src="CopilotStatusNotifier/Assets/CopilotStatusNotifier.png" alt="Copilot Status Notifier 圖示" width="128">
  </a>
</p>

# Copilot Status Notifier for Visual Studio

[English version](README.md)

[![Visual Studio Marketplace](https://vsmarketplacebadges.dev/version/Heresy.CopilotStatusNotifier.svg)](https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier)

Copilot Status Notifier 是一個 Visual Studio 擴充套件（VSIX），透過分析 GitHub Copilot 的活動狀態，在需要使用者介入或狀態變化時，根據設定發出通知，方便多工操作。

支援的通知方式：
- 工作列圖示狀態
- 工作列閃爍
- 系統通知

各狀態是否需要哪些形式的通知，都可以在選項中個別針對前景／背景來設定，保有相當的彈性。

Copilot 狀態偵測方法目前有兩種：
- 透過內部的 Copilot.Harness API（預設）
- Copilot 輸出日誌

## 功能

### 狀態圖示

每種 Copilot 狀態會在 Visual Studio 的工作列圖示上顯示不同的標記：

| 處理中 | 等待回答 | 等待權限核准 | 等待使用者操作 | 成功 | 失敗 |
|---|---|---|---|---|---|
| ![處理中](doc/images/busy.png) | ![等待回答](doc/images/ask.png) | ![等待權限核准](doc/images/request.png) | ![等待使用者操作](doc/images/action.png) | ![成功](doc/images/successeded.png) | ![失敗](doc/images/error.png) |

### 預設通知設定

預設值與 **工具 > 選項 > Copilot 狀態通知** 中的表格相同。表格中的值以「前景／背景」表示。

| Copilot 狀態 | 工作列圖示 | 工作列閃爍 | 系統通知 |
|---|---|---|---|
| 處理中 | 是／是 | 否／否 | 否／否 |
| 等待回答 | 是／是 | 是／是 | 否／是 |
| 等待權限核准 | 是／是 | 是／是 | 否／是 |
| 等待使用者操作 | 是／是 | 是／是 | 否／是 |
| 成功 | 是／是 | 否／否 | 否／否 |
| 失敗 | 是／是 | 否／是 | 是／是 |

說明：
- 工作列圖示：處理中顯示忙碌圖示、等待回答顯示問號、等待權限核准顯示黃色三角形驚嘆號、等待使用者操作顯示青綠色滑鼠指標、成功顯示綠色勾號、失敗顯示紅色圓形驚嘆號；閒置時清除圖示。
- 工作列閃爍：等待回答、權限核准或使用者操作時持續閃爍，其他啟用的狀態閃爍三次。

Visual Studio 在前景時，終止狀態會短暫顯示（約一秒）；在背景時則保留，直到 Visual Studio 回到前景。

擴充套件也會在 Visual Studio 的「輸出」視窗新增 **Copilot Status Notifier** 類別，供查看診斷資訊。

### 通知設定

請開啟 **工具 > 選項 > Copilot 狀態通知** 設定通知。

![Copilot 狀態通知設定介面](doc/images/setting_tw.webp)

選項頁包含兩張表，分別控制 Visual Studio 在前景與背景時的行為：

- **前景通知**
- **背景通知**

每張表各有六列，對應可設定的 Copilot 狀態（處理中、等待回答、等待權限核准、等待使用者操作、成功、失敗），並提供三種通知方式。閒置（沒有進行中的 Copilot 工作）不在表中；它一律清除工作列圖示，且不會閃爍或發出系統通知。

| 欄位 | 效果 |
|---|---|
| 工作列圖示 | 在 Visual Studio 工作列按鈕顯示該狀態的圖示 |
| 工作列閃爍 | 閃爍工作列按鈕與視窗標題列：等待回答、權限核准或使用者操作時持續閃爍，其他啟用的狀態閃爍三次 |
| 系統通知 | 顯示 Windows 系統通知 |

列不可新增、移除或重新命名。變更後不需重新啟動 Visual Studio 即可生效。預設值與上方[預設通知設定](#預設通知設定)表格相同。

### 狀態來源

> **0.4.0 預設使用新的 Copilot.Harness 後端。** 如果遇到狀態辨識異常或其他問題，請至 **工具 > 選項 > Copilot 狀態通知** 切換回舊的 **Copilot 輸出日誌** 機制。

在 **工具 > 選項 > Copilot 狀態通知** 中，**主要來源** 可選擇 Copilot 狀態的權威來源（變更後不需重新啟動 Visual Studio 即可生效）：

- **Copilot.Harness**（預設）：以唯讀方式訂閱 `Microsoft.VisualStudio.Copilot.Core.dll` 與 `Microsoft.VisualStudio.Copilot.dll` 提供的 Copilot.Harness 後端事件；若啟動失敗或來源不可用，會自動回退到 **Copilot 輸出日誌**。
- **Copilot 輸出日誌**（舊機制）：增量讀取 **GitHub Copilot** Output 類別中新追加的文字（不會切換目前選取的 Output 類別）。

擴充套件會根據作用中來源辨識 Copilot 工作生命週期與等待事件、追蹤工作階段及相關工具呼叫，再依設定更新工作列 Overlay、觸發閃爍或發送系統通知。當作用中的來源不可用或被重設時，擴充套件會清除追蹤狀態，不會因為一段時間沒有新輸出就推定工作成功。

> **注意**：`Copilot.Harness` 屬於無文件化的內部 API，而 `Copilot 輸出日誌` 的格式也沒有官方參考設計；之後 Visual Studio 或 GitHub Copilot 改版時，兩種方式都隨時可能造成偵測失效。

### 診斷

擴充套件會將診斷資訊寫入 **Copilot Status Notifier** Output 類別。若要啟用詳細記錄，請在擴充套件選項中開啟 **偵錯資訊**。詳細說明請參閱 [DEVELOPMENT_TW.md](doc/DEVELOPMENT_TW.md#偵錯與診斷)。

## 系統需求

- Windows 10 或更新版本，且已啟用此應用程式的系統通知
- Visual Studio 2026，版本 18.12 或更新版本
- GitHub Copilot 擴充套件及其 **GitHub Copilot** Output 類別

## 安裝

從 [Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=Heresy.CopilotStatusNotifier) 安裝，或使用 Visual Studio 擴充功能安裝程式安裝建置產生的 VSIX：

```text
CopilotStatusNotifier\bin\Release\vs18_12\CopilotStatusNotifier.vsix
```

擴充套件會在 Visual Studio 中自動啟動。若要查看診斷資訊，請開啟 **檢視 > 輸出**，並選取 **Copilot Status Notifier**。

## 開發

建置、測試、偵錯與實驗環境操作說明請參閱 [DEVELOPMENT_TW.md](doc/DEVELOPMENT_TW.md)。

## 更新紀錄與已知問題

- [更新紀錄](CHANGELOG_TW.md)
- [已知問題](KNOWN_ISSUES_TW.md)

## 隱私與限制

- 擴充套件以唯讀方式訂閱 Copilot.Harness 後端事件（或切換回舊機制時監看本機 Copilot 輸出日誌）；即使啟用 **偵錯資訊**，也不會刻意保存或記錄提示詞、回答、工具參數或原始 Output 行。詳細診斷會記錄事件類型、縮短的關聯識別碼、設定與通知決策、工作列請求、處理程序／視窗識別碼及錯誤。
- 預設的 **Copilot.Harness** 主要來源依賴沒有公開文件的 Visual Studio Copilot 內部 API（`Microsoft.VisualStudio.Copilot.Core.dll` 與 `Microsoft.VisualStudio.Copilot.dll`，組件版本 `18.13.0.0`／VS `18.13.1112.25693`，標記為 `VSCOPILOT_API`／`VSCOPILOT_BACKEND`）。它可能隨 VS／Copilot 更新而變更或失效；啟動失敗或不可用時會自動回退到 Copilot 輸出日誌，也可在 **工具 > 選項 > Copilot 狀態通知** 手動切換回舊機制。
- 舊的 **Copilot 輸出日誌** 狀態判斷依靠 GitHub Copilot Output 的輸出行；若 Visual Studio 或 GitHub Copilot 改變輸出格式，擴充套件可能無法正確辨識狀態。
- 工作列 Overlay 與閃爍效果會受 Windows 工作列行為影響；多個 Visual Studio 視窗群組在一起時，顯示位置可能較難預測。
