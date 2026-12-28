# Copilot Status Notifier 架構

> **文件性質：現行架構、設計邊界與分階段實作紀錄。** 適用版本 **0.4.0**。
> 本文件整併原「目前架構」與「架構重構計畫」；前半描述目前實作與責任邊界，後半保留設計理由、階段紀錄、驗證證據與未完成項目。
>
> **Output 是預設 Primary。** P5 已提供 Visual Studio 內建選項 `copilotStatus.primarySource`，可在 Output／Harness 之間即時切換；Harness Primary 仍屬實驗性，尚未完成 Experimental Instance 驗證。
>
> P4 的 Harness／MEF Shadow 預設關閉，只產生去識別差異診斷，不寫入正式 Store、不觸發 Overlay、Flash 或 Toast。核心 Exp 的 TC-21～TC-23 已通過；TC-24～TC-26 與 P3 真實 DTE／Exp 驗收已於 2026-12-28 暫緩，未驗證項目不得視為通過。Brokered Service／Hook 對內建 Chat UI 不可行。
>
> 現行功能規格與狀態判定請參閱 [CopilotStatusNotifier.md](../CopilotStatusNotifier/CopilotStatusNotifier.md)；建置、偵錯與 Exp 操作請參閱 [DEVELOPMENT_TW.md](DEVELOPMENT_TW.md)。

## 目錄

- [1～3：架構概觀、設計目標與責任邊界](#1-架構概觀)
- [4～8：來源、State Core、通知與平台模組](#4-來源契約與來源管理)
- [9～13：執行流程、Hosting、資料契約、Threading 與診斷](#9-執行流程)
- [14～16：測試、分階段實作紀錄與全域驗收](#14-測試策略與測試模組)
- [17～19：完成邊界、風險與參考文件](#17-目前完成邊界)
- [附錄 A～C：類別圖與建議程式目錄](#附錄-a高階類別圖)

## 1. 架構概觀

系統的主要資料流與分層如下。先以簡略架構圖呈現主要層級，再列出目前元件關係。

```mermaid
flowchart LR
	Output["Visual Studio Output<br/>GitHub Copilot pane"]
	Harness["Harness / MEF<br/>唯讀 backend 觀察"]
	Monitoring["Monitoring<br/>來源讀取、訂閱與事件解析"]
	State["State Core<br/>Session 與活動狀態"]
	Host["Hosting<br/>Controller、Primary Host 與生命週期"]
	Notifications["Notifications<br/>政策與分派"]
	Windows["Windows 通知通道<br/>Overlay / Flash / Toast Helper"]

	Output --> Monitoring
	Harness --> Monitoring
	Monitoring --> State
	State --> Host
	Host --> Notifications
	Notifications --> Windows
	Host -.-> Monitoring
	Host -.-> State
```

### 1.1 目前元件關係

```mermaid
flowchart LR
	subgraph "Visual Studio / Hosting"
		DTE["DTE2<br/>GitHub Copilot Output pane"]
		Host["CopilotStatusNotifierPackage<br/>CopilotStatusNotifierController"]
		PrimaryHost["CopilotPrimarySourceHost"]
		Stores["CopilotNotificationSettingsStore<br/>CopilotPrimarySourceSettingsStore<br/>CopilotDebugSettingsStore<br/>CopilotStatusNotifierLog"]
	end

	subgraph "Monitoring / Source"
		OutputCoordinator["Output<br/>CopilotSourceCoordinator"]
		HarnessCoordinator["Harness<br/>CopilotSourceCoordinator"]
		Monitor["CopilotOutputMonitor"]
		Parser["CopilotEventParser"]
		OutputAdapter["CopilotOutputSourceAdapter"]
		HarnessAdapter["CopilotHarnessShadowAdapter"]
		MefSource["CopilotHarnessMefObservationSource"]
		ShadowDiagnostics["CopilotShadowDiagnostics"]
	end

	subgraph "State / State Core"
		Core["ICopilotStateCore<br/>CopilotStateCoreAdapter"]
		Machine["CopilotStateMachine"]
		Attribution["CopilotAttributionResolver<br/>CopilotEventIndex"]
		Phase["CopilotEventPhaseTracker<br/>CopilotHistoryImporter"]
	end

	subgraph "Notifications"
		NotifyCoord["CopilotNotificationCoordinator"]
		Policy["CopilotNotificationPolicy"]
		SettingsModel["CopilotNotificationSettings<br/>CopilotNotificationStateDefinitions"]
		Dispatcher["CopilotNotificationDispatcher"]
	end

	subgraph "Shell / Windows"
		Overlay["TaskbarOverlayController"]
		Flash["TaskbarAttentionController"]
		Toast["CopilotToastNotificationController"]
	end

	Helper["Toast Helper<br/>CopilotStatusNotifierToastHelper.exe"]

	DTE --> Monitor
	Monitor --> Parser
	Monitor -->|"events / status"| OutputAdapter
	OutputAdapter --> OutputCoordinator
	MefSource --> HarnessAdapter
	HarnessAdapter --> HarnessCoordinator
	PrimaryHost --> OutputCoordinator
	PrimaryHost -->|"首次需要時建立"| HarnessCoordinator
	OutputCoordinator --> Core
	HarnessCoordinator --> Core
	Core --> Machine
	Machine --> Attribution
	Machine --> Phase
	Core -->|"snapshot / Diagnostic / TerminalReached"| PrimaryHost
	PrimaryHost -->|"active transition / status"| Host
	Host -->|"Poll / Tick / AcknowledgeTerminal / SwitchTo"| PrimaryHost
	Host -.->|"Shadow 診斷"| ShadowDiagnostics
	ShadowDiagnostics -.-> HarnessAdapter
	Host -->|"分派通知"| NotifyCoord
	NotifyCoord -->|"建立計畫"| Policy
	Policy --> SettingsModel
	NotifyCoord -->|"執行"| Dispatcher
	Dispatcher --> Overlay
	Dispatcher --> Flash
	Dispatcher --> Toast
	Toast --> Helper
	Host -.->|"讀取設定 / 寫入日誌"| Stores
	Stores -.->|"設定變更"| Host
```

`CopilotPrimarySourceHost` 只啟動目前 authoritative coordinator；inactive source 的事件與狀態不轉發。Output Primary 且 Shadow flag 啟用時，Controller 另行組裝 Shadow 管線；切到 Harness Primary 時不啟動 Shadow。

### 1.2 分層與責任

| 層級 | 主要責任 | 不負責的事 |
| --- | --- | --- |
| Hosting | Visual Studio 服務、套件生命週期、設定、前景判斷、時鐘、Primary 切換與物件組裝 | Output 格式解析、session reducer、原生通知 API 細節 |
| Monitoring | Output 連接、Harness 唯讀訂閱、增量讀取、事件解析、來源健康、generation 與來源路由 | 活動狀態的最終判定、通知政策 |
| State | 標準事件、session 歸屬、狀態轉移、時間規則、replay 與 snapshot | DTE、Windows API、Toast 程序 |
| Notifications | 通知政策、去重、通知順序、終態通知與通道錯誤隔離 | Output 讀取、session 歸屬 |
| Shell | Windows 工作列、Visual Studio HWND 與原生 API 互操作 | Copilot 事件語意 |
| Toast Helper | 獨立程序中的 Windows App SDK 通知、註冊與通知啟動 | Visual Studio 內的狀態推斷 |

## 2. 設計目標與原則

目前產品已涵蓋 Output 來源讀取、事件解析與歸屬、多 session 狀態維護、聚合狀態，以及 Overlay、Flash、Toast 等呈現。不穩定的主要邊界是 Copilot 狀態來源：Output 格式不是穩定公開契約；Brokered Service 與 Hook 雖提供結構化 API，但實測無法觀察內建 Copilot Chat UI。內建 Chat 目前可行的替代來源是 MEF／Harness backend，但它仍是內部、版本相依 API。

架構採用輕量 Hexagonal Architecture 與單向事件流程：來源轉成標準事件，核心 reducer 更新狀態，投影與通知策略各自消費狀態變更。保留現有實作與行為，分階段搬移，不先拆成多個專案或引入全域 Event Bus／外掛框架。

### 目標

- 讓 Output、Harness／MEF、Replay/Mock 等來源可替換，來源特有解析不滲入狀態核心；Brokered Service／Hook 僅在 API-created sessions 需求下另案評估。
- 將 Copilot 工作狀態與來源健康、資料新鮮度分開表達；來源中斷不等於 Idle、成功或取消。
- 以單一狀態核心維護 session/work、時間規則及終態，讓不同 UI 投影不各自推導狀態。
- 讓 Overlay、Flash、Toast 各自有明確的觸發語意、策略與錯誤邊界。
- 可在不啟動 Visual Studio 或 Windows 通知元件的情況下，測試主要狀態規則及重播事件。
- 維持資料最小化：不保存原始對話、回答、工具參數或原始 Output 行。

### 非目標

- 不宣稱 Harness／MEF 等內部 API 已足以取代現有 Output 來源，也不預設多個來源可無條件融合。
- 不重新定義現有使用者可見狀態、通知設定、狀態優先序或現有逾時規則；若需調整，應另立需求並更新規格與測試。
- 不新增 Chat UI、inline completion/NES 監控，亦不要求導入資料庫、雲端服務、通用訊息匯流排或動態外掛機制。
- 不要求第一階段就新增專案或大規模改寫現有狀態機。

### 現況痛點與整理方向

| 現況 | 架構風險 | 整理方向 |
| --- | --- | --- |
| Output 輪詢、增量讀取及文字解析與來源格式相依 | 格式改變可能影響狀態推導；來源生命週期及失效處理分散 | 將讀取、解析、歸屬封裝在來源 adapter，輸出標準事件及來源健康更新 |
| Controller 協調輪詢、前景判定及多種通知呈現 | 流程協調、產品政策、平台呼叫容易混在一起 | 將 Host 協調與通知 Policy/Dispatcher 分開，Controller 逐步縮減為組裝與生命週期入口 |
| 狀態機承擔事件處理、session/work 關聯、時間規則和聚合 | 規則集中且與輸入模型耦合，替換來源時較難隔離驗證 | 以明確輸入事件與 reducer/store 維持核心，按責任切分而非重寫全部規則 |
| 來源 reset/unavailable 會清除狀態 | 狀態重設與來源健康可能混為一談，未來多來源接替時容易短暫誤判 | 健康/可用性獨立建模；何時清除或保留要由明確的同步與狀態政策決定 |
| 聚合 Overlay 與逐 session 終態 Toast 需求不同 | 單一優先序若被多種呈現共用，會遮蔽逐工作事件 | 同一 Store 提供不同 Projection；聚合狀態與逐 session/work 終態事件分離 |

## 3. 責任邊界

```text
					 VSIX Host / Composition
		(生命週期、設定、前景狀態、時鐘、相依性組裝)
			   │                         │
			   ▼                         ▼
   Primary Source Host          Notification Dispatcher
   (Primary/Shadow、健康度、      (平台 API / Windows Toast)
	generation、同步政策)                    ▲
	  │         │                             │
	  ▼         ▼                             │
  Output    Harness/MEF       ┌───────────────┴──────────────┐
  Adapter     Adapter         │ Notification Policy / Planner │
	  └──────┬──────┘         └───────────────▲──────────────┘
			 │ Normalized events              │ state + transitions
			 ▼                                │
   State Core (session/work store + reducer + time rules)
			 │
	┌────────┴─────────┐
	▼                  ▼
Aggregate Projection   Per-session/work transitions
(Overlay / Flash)       (終態 Toast 等事件通知)
```

| 區塊 | 責任 | 不負責 |
| --- | --- | --- |
| **VSIX Host / Composition** | 啟停套件、取得 VS 服務、讀取設定、提供前景狀態與時鐘、建構相依物件及安全解除訂閱 | 狀態語意、來源文字解析、通知優先序的實作細節 |
| **狀態取得（Source Adapters）** | 連接一種來源、讀取/訂閱、解析來源格式、保留來源內事件鏈與識別碼、把資料轉成標準事件；回報來源健康與同步資訊 | 跨來源仲裁、需要 active session/root context 的最終歸屬、產品層聚合、使用者通知 |
| **Primary Source Host / Coordinator** | 管理來源啟停、Primary/Shadow/Fallback 模式、來源健康、來源 generation、切換與同步邊界 | 猜測狀態或讓 Shadow 事件直接改變正式狀態 |
| **狀態管理（State Core）** | 套用標準事件、管理 session/work 狀態與關聯、依 active session/root context 做保守歸屬與隔離、處理時間規則、去重、終態轉移，發布狀態變更 | VS SDK、DTE、Windows API、來源原始文字與通知呈現 |
| **Projection** | 從同一份狀態產生聚合呈現模型與逐 session/work 轉換 | 改寫核心狀態或各自再做事件解析 |
| **通知（Policy + Dispatcher）** | Policy 根據狀態/轉換、前景、設定產生明確計畫；Dispatcher 執行 Overlay、Flash、Toast，回報結果 | 推斷 Copilot 工作生命週期、改動 State Store |

維持單一 VSIX 專案即可完成上述分界。只有當依賴或部署需求明確要求時，才考慮將純核心另拆專案；不得為了形式上的三層而拆出大量薄 wrapper。

## 4. 來源契約與來源管理

### 4.1 標準化來源介面

介面型別與非同步細節配合現有 C# 版本及專案慣例定稿。概念上，來源提供啟動/停止、能力描述、健康狀態，以及標準化更新串流；來源本身不直接呼叫 State Core 或通知 UI。

```text
IStatusSource
  SourceId
  Capabilities
  StartAsync(sink, cancellationToken)
  StopAsync(cancellationToken)

Source sink / update
  NormalizedEvent | SourceHealthChanged | SnapshotBoundary
```

生命週期需支援取消、解除訂閱、重連、錯誤回報及重複啟停保護。Brokered Service／Hook 的 proxy、session、註冊，以及 Harness／MEF 的 backend、session cache 與 observable 訂閱，都必須由 adapter 成對釋放。Hook 是決策點時，監測實作不得改變 Copilot 的決策或阻塞回應管線；Harness／MEF 監測必須唯讀，不得呼叫 `Respond(...)` 等會改變 session 或 request 狀態的 API。相關約束見 [API 調查文件](archive/copilot-status-api.md)。

### 4.2 標準事件欄位

| 欄位 | 用途 | 規則 |
| --- | --- | --- |
| `SourceId` / `SourceGeneration` | 識別來源及該次訂閱世代 | Coordinator 切換或重啟時遞增 generation；舊世代晚到事件拒收 |
| `EventId` / `Sequence` | 去重及來源內排序 | 只在來源可提供可靠值時使用；不可把不同來源的序號直接互相比較 |
| `OccurredAt` / `ObservedAt` | 事件時間與接收時間 | 時鐘語意需明確；核心逾時計算使用可替換時鐘，而不是依賴外部時間戳 |
| `SessionId` | 關聯 Copilot session | 允許未知；不可為了填欄位而猜 session |
| `WorkId` / correlation IDs | 關聯一次工作、工具、請求或互動 | 僅在來源提供或 adapter 可可靠建立時使用；缺少識別碼時遵照保守歸屬規則 |
| `Kind` / 純量欄位 | 表達開始、進度、等待、完成、取消、失敗等已驗證語意 | 避免攜帶提示詞、回答、原始 payload 或任意未篩選文字 |
| `Origin` | 區分 Live、Snapshot、Replay | Snapshot 是狀態同步資料，不自動等同工作開始或終態事件；Replay 不補發即時通知 |

標準事件採明確型別或受限的 enum/record，不用無約束字串作為核心事件種類。事件模型以核心所需最小資訊為原則，來源未提供的語意維持 Unknown/未識別，不偽造成功、取消或權限等待。

### 4.3 能力、健康度與來源狀態

- **Capabilities** 描述來源已驗證能提供哪些資訊，例如 session 列舉、開始/完成、提問等待或權限等待。未實測的能力不得宣稱支援。
- **Health** 描述來源本身狀態。`CopilotSourceHealthTracker` 使用 `Unknown`／`Healthy`／`Unavailable`，與 Copilot 的 `Working`、`Waiting`、終態及 `Idle` 分開保存。
- 來源 adapter 另以 `Available`／`Reset`／`Unavailable` 回報同步狀態；`Unavailable` 表示目前無法可靠觀測，不等於沒有工作。
- 目前相容政策仍會在 Output reset/unavailable 時清除 session、通知去重、Flash 與 Overlay；這是重新同步前的投影清理，不代表已知 Idle，也不產生終態。
- 輸入無法解析、無法歸屬或超出來源能力時，記錄經去識別的診斷並隔離該筆事件；不把解析失敗包裝成成功狀態。

| 來源狀態 | Coordinator 處理 | Controller 處理 |
| --- | --- | --- |
| `Available` | 更新來源健康資訊並發布狀態 | 記錄 Output 已附加；從目前尾端監控新輸出 |
| `Reset` | 重設 State Core，清除 session projection 與歸屬資料 | 重設通知政策與平台通知狀態，記錄重新同步 |
| `Unavailable` | 重設 State Core，清除 session projection 與歸屬資料 | 重設通知政策與平台通知狀態，記錄來源不可用 |

來源不可用不代表 Copilot 工作成功、失敗、取消或正在等待；系統不會因來源失效而偽造終態事件。

### 4.4 Primary、Shadow 與切換

1. Output adapter 是預設 **Primary**，其事件才可更新正式 State Store。
2. 新來源先以 **Shadow** 運作：比對健康度、session 數量、事件類別及狀態轉移差異，不可觸發使用者通知，也不寫入正式 Store。
3. 只在能力及差異經人工/自動驗證後，才允許指定新 Primary；每次僅一個來源對正式狀態具權威性。
4. Fallback 不是同時融合。切換時需建立明確同步邊界，遞增 generation、處理去重並避免舊來源回呼污染狀態。
5. 若無法確認新來源與舊來源表示的是同一個 session/work，採保守重新同步；不可把不同來源的相似事件拼成虛構生命週期。
6. 切換期間 Replay/Snapshot 不重播歷史 Toast；成功同步後依最新 Projection 重新套用 Overlay。

目前 P5 的實際控制與行為如下：

- VS 內建選項 `copilotStatus.primarySource` 提供 `output`／`harness`，預設 `output`，`RequiresRestart = false`；不再使用環境變數切換 Primary。
- Controller 啟動時讀取設定，並在 host 啟動後訂閱設定變更；快速連續切換會序列化並合併 pending request。
- `CopilotPrimarySourceHost` 只啟動 active coordinator；inactive source 的事件／狀態不轉發。Harness coordinator 於首次需要時建立。
- 切換時停止舊來源、啟動新來源，並以新 coordinator 的 State Core 重建狀態；generation 由 child coordinator 隔離。
- `IsRebuildPending` 讓 Controller 在切換／Reset 後的第一個 rebuild tick 抑制 terminal／snapshot 通知，並重置通知狀態。
- Harness 啟動失敗或執行中 `Unavailable` 會自動回退 Output；`SwitchTo(Output, reason)` 提供快速回退 API，VS 選項也可直接切回 Output，無需重啟。
- 切到 Harness 會停止既有 Shadow；回 Output 不自動重啟 Shadow。Output Primary 且 Shadow flag 啟用時，保留原 Shadow 行為。

### 4.5 Monitoring／Source 模組

Monitoring 將不穩定的來源格式隔離在來源邊界內，對外提供標準事件與來源狀態。

| 檔案 | 功能與責任 |
| --- | --- |
| [Monitoring/CopilotSourceContracts.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceContracts.cs) | 定義 `Primary`／`Shadow` 角色、`Available`／`Reset`／`Unavailable` 狀態、帶 generation 的事件參數，以及 `ICopilotSourceAdapter`。 |
| [Monitoring/CopilotPrimarySourceHost.cs](../CopilotStatusNotifier/Monitoring/CopilotPrimarySourceHost.cs) | 管理 Output／Harness 兩個 coordinator 的 authoritative 切換、lazy Harness 附加、generation 隔離、rebuild 邊界與 Harness 失敗回退。 |
| [Monitoring/CopilotPrimarySourceFeature.cs](../CopilotStatusNotifier/Monitoring/CopilotPrimarySourceFeature.cs) | 定義 Primary 來源 enum、VS 設定值 `output`／`harness` 與解析；`mef` 僅作相容解析，正式設定值為 `harness`。 |
| [Monitoring/CopilotOutputMonitor.cs](../CopilotStatusNotifier/Monitoring/CopilotOutputMonitor.cs) | 附加 `GitHub Copilot` Output pane，從目前尾端開始增量讀取，處理換行、過長行、重連、截斷與快速清空／寫回，並發布事件及來源狀態。 |
| [Monitoring/CopilotEventParser.cs](../CopilotStatusNotifier/Monitoring/CopilotEventParser.cs) | 以 regex 將 Output 行轉換為 `CopilotEvent`，解析 session、send、tool、permission、plan、error、idle、restore、replay 與 envelope metadata；`(type=...)` 只取事件 header，payload 內文字不可偽造事件型別，`debugger_wait` 的 `waitMode` 只讀 args JSON top-level 欄位。 |
| [Monitoring/CopilotOutputSourceAdapter.cs](../CopilotStatusNotifier/Monitoring/CopilotOutputSourceAdapter.cs) | 封裝 `CopilotOutputMonitor`，附加 generation、維護來源健康、轉發事件與狀態，並在每位訂閱者呼叫前檢查生命週期與 generation。 |
| [Monitoring/CopilotSourceCoordinator.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceCoordinator.cs) | 統一持有並操作 `ICopilotStateCore`。負責來源啟停、Poll、BeginPoll、Process、Tick、snapshot、終態確認、reset、Primary／Shadow 路由與 generation 隔離。 |
| [Monitoring/CopilotSourceHealth.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceHealth.cs) | 追蹤 `Unknown`／`Healthy`／`Unavailable` 健康狀態、reset 次數與最後觀察時間。它與 Copilot 活動狀態是不同的概念。 |
| [Monitoring/CopilotHistoryImporter.cs](../CopilotStatusNotifier/Monitoring/CopilotHistoryImporter.cs) | 統計 replay 匯入總數與各 session 匯入數量，不保存原始對話或 Output 內容。 |
| [Monitoring/Harness/CopilotHarnessObservation.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessObservation.cs) | 定義去識別 Harness 觀察契約與來源抽象；不包含 prompt、回答、工具參數或 inline answer。 |
| [Monitoring/Harness/CopilotHarnessEventMapper.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessEventMapper.cs) | 將回應、工具、權限、inline request 與 session 生命週期映射為標準事件，處理 `ask_question` 關聯、synthetic input wait、session 替換與終態清理。 |
| [Monitoring/Harness/CopilotHarnessShadowAdapter.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessShadowAdapter.cs) | 將觀察來源包成 Shadow adapter，提供 generation 隔離、健康狀態、逐訂閱者例外隔離與成對資源釋放。 |
| [Monitoring/Harness/CopilotHarnessShadowFeature.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessShadowFeature.cs) | 讀取 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW`；僅 `1`、`true`、`yes`、`on`（不分大小寫）啟用，預設關閉。此旗標只控制 Shadow，不控制 Primary。 |
| [Monitoring/Harness/CopilotHarnessMefObservationSource.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessMefObservationSource.cs) | 唯讀探索 `ICopilotBackend`／`ISessionSource`，處理同 key session 替換、歷史 replay、null progress、inline request `State` 與逐來源 `SessionsReady` 聚合／恢復；非 transcript session 等待歷史就緒後才訂閱，並過濾 replayed tool 與非 `Pending` 初始 confirmation／user-input。 |
| [Monitoring/Harness/HarnessHistoryReadinessGate.cs](../CopilotStatusNotifier/Monitoring/Harness/HarnessHistoryReadinessGate.cs) | 以 `IBackendSessionHistoryReadiness.EnsureHistoryReadyAsync` 建立 replay／live 邊界；僅重試可恢復的 `InvalidOperationException`，就緒 callback 例外不重試，Dispose 時取消等待。 |
| [Monitoring/Harness/HarnessObservationPolicy.cs](../CopilotStatusNotifier/Monitoring/Harness/HarnessObservationPolicy.cs) | 定義 replayed tool 過濾與 confirmation／user-input 初始狀態僅接受 `Pending` 的可測試政策。 |
| [Monitoring/Harness/CopilotShadowDiagnostics.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotShadowDiagnostics.cs) | 以獨立 Shadow State Core 產生去識別差異診斷；session ID 僅保留截斷雜湊，且診斷例外不外溢。 |

Harness／MEF Shadow 僅在 feature flag 啟用時由 Controller 組裝；MEF callback 經 UI thread dispatch，Shadow 失敗不影響 Primary。

### 4.6 Output 來源的重要限制與同步規則

- 重新附加時從目前 Output 尾端開始，不重放離線 backlog。
- 每次最多讀取 128 KiB；單行超過 4096 字元時，丟棄至下一個換行。
- DTE absolute offset 是 **1-based**。
- DTE 將 CRLF 等 newline sequence 視為一個 offset 位置，但 .NET 字串中的 `\r\n` 是兩個 UTF-16 code units，因此不能用 `string.Length` 反推 DTE offset。
- 讀取錨點保存 DTE 起始／結束 offset，以及最多 256 個 DTE offset 位置範圍的 64-bit FNV-1a 雜湊；不保存原始 Output。
- 若 end offset 縮小或錨點雜湊不符，該次 Poll 只重設 reader 並發布 `SourceReset`，下一次 Poll 才讀取新內容。
- 錨點不是完整文件版本機制；若替換後相關範圍內容完全相同，仍可能無法辨識替換。
- 來源回呼位於 Output I/O 例外邊界之外，訂閱者例外不會被誤判為來源不可用。

### 4.7 Generation 與例外邊界

- Adapter 與 Coordinator 都在事件、狀態及 transition 的每位訂閱者呼叫前重新檢查目前 generation。
- 訂閱者例外會逐人隔離；某位訂閱者 Stop、Start 或 Dispose 後，舊世代資料不會繼續發給後續訂閱者。
- Coordinator 對每個事件處理前也檢查 generation；`Shadow` 事件不進入正式 State Core。
- Output Poll 的 I/O 例外邊界處理 `COMException`、`InvalidCastException`、`ArgumentException`；事件與狀態發布則在邊界外逐訂閱者隔離例外。
- Harness／MEF 的 Sessions／ChatEvents callback 可能來自背景執行緒；Controller 透過 `DispatchShadow` 排入 UI thread，dispatch、診斷、比較與終態確認例外均被隔離。

## 5. 狀態管理核心

### 5.1 狀態模型

保留現有七種使用者可見狀態（包含 Waiting for user action）與 Idle 語意，不直接把來源健康加入這個 enum。核心資料概念分為：

- **Session**：Copilot 對話/Agent session 的生命週期、活動時間、來源關聯與已知終態。
- **Work**：若來源可辨識一次 request/turn/工作，追蹤它的狀態及關聯識別碼；來源無法可靠辨識時，沿用 session 層級模型，不能硬造 WorkId。
- **Wait item**：提問、權限請求、計畫確認、使用者操作等待等可獨立解除的等待；使用其對應識別碼與 session/work 關聯。
- **Source health**：由 Coordinator 管理，與 Session/Work Store 分開；Projection 可讀取健康度，但狀態 reducer 不將來源失聯當作工作終態。
- **Transition**：由 Store/reducer 在狀態真正改變時產生，用於逐 session/work 的終態通知與診斷，避免每次輪詢都重複觸發。

以上是邏輯模型，不要求立即增加多個 class 或持久化儲存。目前以 adapter/wrapper 包住既有狀態機，逐步抽離依賴。

### 5.2 單向資料流

```text
Source update
   → 驗證 generation / 去重 / 歸屬
   → Reducer.Apply(event, now)
   → State Store 更新 + 0..N transitions
   → Projection 計算最新視圖
   → Policy 產生 NotificationPlan
   → Dispatcher 執行並回報結果
```

- Reducer 是唯一修改 session/work 狀態的入口。定時 tick 也轉為明確的內部 `Tick` 輸入，繼續套用既有 timeout/確認規則；`BeginPoll()` 仍是權限確認所需的輪詢邊界，不以泛用 Tick 取代。
- Store 在同一筆更新中原子地更新狀態與輸出轉換；副作用（VS API、Toast、檔案/Output 診斷）不在 reducer 內執行。
- 狀態與轉換以明確的同步流程傳遞；避免引入無型別、無所有權的全域 Event Bus。
- 不可歸屬事件需隔離且可診斷；不可靜默丟棄或套用至所有 active session。
- 時間由 `ICopilotClock` 提供，方便以固定時間測試邊界。Output 事件時間仍是觀察時間，尚未宣稱完成單調時鐘遷移。

### 5.3 State／State Core 模組

State 模組是正式狀態判定所在，不依賴 DTE、Windows API 或通知平台。

| 檔案 | 功能與責任 |
| --- | --- |
| [State/CopilotEvent.cs](../CopilotStatusNotifier/State/CopilotEvent.cs) | 定義來源事件資料，包括事件種類、時間、session、tool、request、permission、結果、boundary、event／parent ID、ephemeral 與 Live／Replay origin。 |
| [State/CopilotStateCore.cs](../CopilotStatusNotifier/State/CopilotStateCore.cs) | 定義標準 `CopilotStateCoreEvent`、`CopilotStateCoreTick`、有序 `Diagnostic`／`TerminalReached` outputs、`CopilotStateCoreTransition` 與 `ICopilotStateCore`。 |
| [State/CopilotStateCoreAdapter.cs](../CopilotStatusNotifier/State/CopilotStateCoreAdapter.cs) | 包含事件雙向轉換器與 State Core adapter。包住既有 `CopilotStateMachine`，收集 reducer 依序產生的輸出，不重寫正式 reducer。 |
| [State/CopilotStateMachine.cs](../CopilotStatusNotifier/State/CopilotStateMachine.cs) | 維護多 session 狀態、事件歸屬、replay、等待狀態、終態、時間規則與聚合 snapshot；同檔案也定義 `CopilotActivity`、snapshot 與 terminal event args。 |
| [State/CopilotEventAttribution.cs](../CopilotStatusNotifier/State/CopilotEventAttribution.cs) | `CopilotEventIndex` 與 `CopilotAttributionResolver` 處理 event、parent、root、tool、request 的 session 歸屬；無法安全歸屬時進入 quarantine。 |
| [State/CopilotEventPhaseTracker.cs](../CopilotStatusNotifier/State/CopilotEventPhaseTracker.cs) | 區分 Live／Replay，追蹤 replay session 與剩餘 persisted event 數量。 |
| [State/CopilotClock.cs](../CopilotStatusNotifier/State/CopilotClock.cs) | 提供 `ICopilotClock` 與系統時鐘實作，讓逾時、確認延遲與終態可測試。 |

### 5.4 狀態與投影規則

活動狀態包括：

- `Idle`
- `Busy`
- `WaitingForAnswer`
- `WaitingForPermission`
- `WaitingForAction`
- `Succeeded`
- `Cancelled`
- `Failed`

多個 active session 的聚合等待優先序為：

```text
WaitingForPermission
	→ WaitingForAnswer
	→ WaitingForAction
	→ Busy
```

沒有 active session 時，終態投影優先序為：

```text
Failed → Cancelled → Succeeded
```

`Tick` 負責 error／abort confirmation delay、idle without completion、send liveness 與 stale session timeout。目前預設時間規則包括：error／abort 確認各 2 秒、idle without completion 6 秒、send liveness 10 分鐘、stale session 30 分鐘；permission 另有 1 秒 grace period、4 次 confirmation polls 與 session 安靜期。

Projection 至少區分：

1. **AggregateStatusProjection**：目前聚合狀態、前景/背景適用上下文及來源健康摘要，供 Overlay 與 Flash policy 使用。
2. **WorkTransitionProjection**：單次 session/work 進入終態、等待開始/解除等變化，供事件型通知與診斷使用。
3. **DiagnosticProjection**：去識別計數與健康資訊，例如來源事件數、隔離數、重連數、generation、最近觀測時間；不可輸出原始行或內容。

### 5.5 權限等待確認與安靜期

**問題**：allow-all 模式下，同一批自動核准的權限請求可能因 Visual Studio Output 視窗的寫入延遲而跨 poll 抵達。2026-12-23 的 `c.log`／`cn.log` 中，3 個 `kind=read` 請求與前 2 個 completion 在同一個 poll 被讀到，最後 1 個 completion 延到下一個 poll；舊規則只看「入庫滿 4 polls 且滿 1 秒」，因此在最後一個 completion 抵達前誤送出 `WaitingForPermission` 通知。

**決策**：權限或計畫等待除了原有的 4 polls 與 1 秒門檻，還必須所屬 session 的 `LastActivity` 已安靜至少 1 秒。任何可歸屬且被接受的新事件都會刷新 `LastActivity`，所以同一批輸出仍在寫入時不會進入等待；真正等待使用者授權時不會再有同 session 事件，安靜期與原門檻同時到期，不增加通知延遲。安靜期以 session 為範圍，其他 session 的輸出不會延後通知。等待一旦確認，會 latch 到該請求完成，避免後續活動讓 Overlay／Toast 狀態閃爍。

**未採用方案**：

- 依賴日誌行的 `HH:mm:ss:fff` 時間戳判斷 completion 先後：Visual Studio 預設 Output 不一定啟用時間戳。
- 單純拉長 grace period 或增加 confirmation polls：會同步延後真正需要授權時的通知。

**限制**：若整批 completion 都延遲超過安靜期，仍無法與真正等待區分；此機制處理的是已觀察到的「同批輸出尚未寫完」情況。

### 5.6 歸屬與 Replay

- 事件可透過明確 session、event index、parent chain、root owner、tool call、request 或唯一 active session 歸屬。
- 無法安全歸屬的事件會進入 quarantine，不會任意套用到其他 session。
- 事件索引最多保留 100000 個事件；replay 使用獨立 work index，避免污染 live mapping。
- Replay 會統計匯入數量並還原必要的狀態上下文，但不補送 live 通知。
- Reset／Unavailable 清除 projection 與通知狀態，不偽造 `Succeeded`、`Cancelled`、`Failed` 或已知 `Idle`。

### 5.7 等待語意與擴充規則

未來新增偵測事件時，先依已驗證語意分類，再重用現有等待生命週期、聚合狀態與通知政策；不因新增工具名稱或來源事件就自動新增使用者可見狀態、通知列或通知種類。

1. 來源 adapter／parser 依已驗證格式轉成有型別的核心語意；例如 `ask_question` 對應回答類工具，但工具開始本身不進入等待，須收到對應 `QuestionsAsked` 事件；精確工具名 `debugger_wait` 且 `waitMode=WaitUI` 才對應使用者操作類等待。未知工具或未驗證模式不得猜測成等待。
2. 同類事件若有相同等待語意及呈現需求，共用顯示狀態與通知設定；只有需要使用者分辨、獨立配置或不同優先序時，才新增可見狀態。相同呈現不代表可共用解除條件：各等待仍須依 session、工具呼叫或請求的可靠識別碼獨立追蹤與解除。
3. `CopilotToolCall` 與 `ToolWaitKind` 將識別碼、工具名稱及等待語意作為不可變資料整體傳遞，避免在來源事件、State Core 與 adapter 的轉換或複製中遺失。
4. 核心從同一組 session 等待資訊判斷是否防止逾時，以及哪些等待已達顯示門檻；兩者不能等同。權限／計畫等待在確認前即防止逾時，但必須經過至少 1 秒且額外 4 次 `BeginPoll()` 才能顯示為 Waiting for permission，也不能遮蔽已可顯示的其他等待。
5. 高優先等待解除後，仍存在的低優先等待應重新顯示；終態 Toast 仍逐 session 發送。

已知限制：

- `QuestionsAsked` 來源事件只有 session ID，沒有可靠工具 ID：目前以最後一個尚未等待的問題作最佳努力匹配，否則建立匿名等待，多候選時無法保證精確。未知 ID 的完成事件只有在唯一未完成候選為匿名問題時才 fallback。實際 Output 是否發出 `QuestionsAsked` 仍待確認。
- 工具與權限識別碼的索引可記錄多個 session；只有唯一 owner 時才以該識別碼歸屬，無其他可靠歸屬且結果模糊時沿用 quarantine。明確 session 或既有 envelope／root context 仍優先。
- 非活動 session 的開始事件不寫入即時工具／請求索引；重播使用獨立的暫時索引，結束時清除，不污染即時索引。

## 6. 通知層

Notifications 將「目前狀態是什麼」與「如何通知使用者」分開。Policy 是純決策層，Dispatcher 只執行平台副作用。

### 6.1 Notifications 模組

| 檔案 | 功能與責任 |
| --- | --- |
| [Notifications/CopilotNotificationCoordinator.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationCoordinator.cs) | 根據政策建立通知計畫並呼叫 Dispatcher；同檔案定義 `CopilotNotificationPlan`、`ICopilotNotificationDispatcher` 與通知錯誤事件。 |
| [Notifications/CopilotNotificationPolicy.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationPolicy.cs) | 依活動狀態、前景／背景與設定決定 Overlay、Flash、Toast；同檔案也定義 `CopilotNotificationSettings`、設定列與表格遷移邏輯。 |
| [Notifications/CopilotNotificationStateDefinitions.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationStateDefinitions.cs) | 集中定義狀態 key、顯示資源、預設通道、schema 版本與持續閃爍規則；目前支援 schema 1／2。 |
| [Notifications/CopilotToastCoordinator.cs](../CopilotStatusNotifier/Notifications/CopilotToastCoordinator.cs) | 對非終態活動做 Toast 去重，並將終態標記為由逐 session terminal event 處理。 |
| [Notifications/CopilotNotificationDispatcher.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationDispatcher.cs) | 將通知計畫轉成 Overlay、Flash、Toast 平台操作，並負責通道 reset 與釋放。 |
| [Notifications/CopilotToastNotificationController.cs](../CopilotStatusNotifier/Notifications/CopilotToastNotificationController.cs) | 啟動獨立 Toast Helper，傳遞活動狀態、Visual Studio 路徑／PID／HWND 與延遲取得的視窗標題；處理註冊修復、helper 結束與卸載清理。 |

### 6.2 三種通知語意

| 通道 | 語意 | 觸發依據 | 例子 |
| --- | --- |
| Overlay | **State-based**：呈現當下聚合狀態 | 聚合 Projection 變更，或目標 HWND 改變後重新套用 | Working、Waiting、終態、Idle 清除 |
| Flash | **Attention-based**：要求使用者注意 | Policy 判定重要狀態首次進入或等待狀態持續時；狀態解除／回前景時停止 | 等待持續閃爍、特定終態有限次閃爍 |
| Toast | **Event-based + aggregate transition**：通知一次性終態，也保留符合設定的非終態狀態轉換提示 | 終態由每個 session/work 首次進入終態觸發；Working/Waiting 等非終態由聚合狀態轉換觸發並去重 | 每個工作的成功、取消或失敗通知，以及背景等待提示 |

現有設定（Foreground/Background、Taskbar icon、Taskbar flash、System notification）由 Policy 消費；設定 schema 及目前 UX 不因架構整理自動改動。`CopilotToastCoordinator` 只負責聚合 Toast 的純決策與去重，終態 Toast 仍由逐 session transition 發出。

### 6.3 Policy、Dispatcher 與通知順序

- `CopilotNotificationPolicy` 輸入狀態／轉換、前景狀態、有效設定與時間，輸出一組明確 `CopilotNotificationPlan`，例如 Set/Clear Overlay、Start/Stop Flash、Show Toast。
- Policy 處理重複事件、狀態相同但 HWND 更新、前景／背景切換，以及每個 session/work 終態只通知一次等 idempotency 規則。
- Dispatcher 僅執行平台副作用，回報請求結果或可診斷錯誤，不自行更改核心狀態。
- `DispatchSnapshot` 保持 **Overlay → Flash → Toast** 順序；各通道獨立捕捉例外，其中一個通道失敗不會抑制其他通道。
- Overlay 設定關閉時以 `Idle` 清除圖示；Flash 由設定與狀態政策決定。
- 非終態 Toast 依活動狀態去重；終態 Toast 由每個 session 的 `TerminalReached` 事件處理，避免一個 session 的失敗／取消遮蔽另一個 session 的成功。
- Toast 標題採延遲取得，只在 Toast 決策為 `Notify` 且 helper 可用時，於 Toast 通道的例外邊界內讀取；Toast 停用、重複抑制或 helper 不可用時不讀取 DTE。
- 延遲與時間常數按責任歸屬：來源輪詢／解析視窗屬 Source；狀態 timeout 屬 State Core；終態顯示時間、閃爍次數及通知冷卻屬 Notification Policy。只有確有使用者情境時才開放設定。
- 取消工作、來源 reset、卸載、HWND 失效等生命週期必須明確停止相關持續效果（例如 Flash），並於重新同步後套用正確狀態。

### 6.4 設定定義與遷移

- 設定使用穩定英文 state key，顯示名稱由字串資源本地化；前景與背景各有獨立通知表。
- `CopilotNotificationStateDefinitions` 集中穩定英文鍵、資源名稱、順序、引入版本、前景／背景預設值及持續閃爍類型；設定 UI 靜態宣告與執行期共用常數，平台圖示和文案仍由平台層負責。
- 遷移只接受已知完整版本：v1 六列或 v2 七列，另可包含一個相容用的舊 `Idle` 列。前景與背景兩表均驗證通過後才寫入；保留舊選擇及相對順序，僅新增缺少的新狀態預設並移除舊 `Idle`。
- 重複、未知、缺漏或無效列會回報且不覆寫；重複遷移不再產生變更。
- Visual Studio 設定 contribution 必須可在編譯期求值，無法直接動態列舉定義。新增狀態仍須加入共用定義、schema version、靜態 enum 與前／背景陣列、在地化資源及所有受支援舊版的遷移測試；僅增加執行期定義不會自動更新設定 UI。

## 7. Shell／Windows 互操作模組

| 檔案 | 功能與責任 |
| --- | --- |
| [Shell/TaskbarOverlayController.cs](../CopilotStatusNotifier/Shell/TaskbarOverlayController.cs) | 透過 `ITaskbarList3.SetOverlayIcon` 設定或清除 Visual Studio 工作列狀態圖示，並處理 COM 重試與釋放。 |
| [Shell/OverlayIconFactory.cs](../CopilotStatusNotifier/Shell/OverlayIconFactory.cs) | 產生並快取各狀態 16×16 icon；`Idle` 回傳空圖示，卸載時釋放原生 icon。 |
| [Shell/TaskbarAttentionController.cs](../CopilotStatusNotifier/Shell/TaskbarAttentionController.cs) | 透過 `FlashWindowEx` 套用、停止或重設工作列閃爍。 |
| [Shell/TaskbarAttentionPolicy.cs](../CopilotStatusNotifier/Shell/TaskbarAttentionPolicy.cs) | 將狀態與設定轉成閃爍請求；有限閃爍為 3 次，等待類狀態可持續閃爍直到前景。 |
| [Shell/VisualStudioWindowProvider.cs](../CopilotStatusNotifier/Shell/VisualStudioWindowProvider.cs) | 從目前 process 與 `IVsUIShell` 解析並快取可用的 Visual Studio 主視窗 HWND。 |
| [Shell/NativeMethods.cs](../CopilotStatusNotifier/Shell/NativeMethods.cs) | 封裝 user32、taskbar COM、`ITaskbarList3` 與 `FLASHWINFO` 等原生宣告。 |

`SetThumbnailTooltip` 已評估沒有明確視覺變化，標記為不適用；目前不是通知通道，也不應視為已實作功能。

## 8. Toast Helper 模組

Toast Helper 是主 VSIX 之外的獨立 .NET 8 Windows App SDK 程式，避免把 Windows App SDK 的通知生命週期直接耦合進 Visual Studio 套件。

| 檔案 | 功能與責任 |
| --- | --- |
| [CopilotStatusNotifierToastHelper/Program.cs](../CopilotStatusNotifierToastHelper/Program.cs) | 處理 `--notify`、`--repair`、`--unregister`，註冊 Windows App Notification、顯示狀態訊息與圖示，並在點擊通知後啟動或還原 Visual Studio。 |
| [CopilotStatusNotifierToastHelper/CopilotStatusNotifierToastHelper.csproj](../CopilotStatusNotifierToastHelper/CopilotStatusNotifierToastHelper.csproj) | 定義 `net8.0-windows10.0.19041.0`、win-x64、self-contained、Windows App SDK 與通知圖示資產。 |
| `CopilotStatusNotifierToastHelper/Assets/` | 提供各活動狀態的 Toast 圖示與應用程式圖示。 |
| [CopilotStatusNotifier/CopilotStatusNotifier.csproj](../CopilotStatusNotifier/CopilotStatusNotifier.csproj) | 主 VSIX 專案，目標框架為 `vs18_12`；`PublishToastHelper` target 以 win-x64、self-contained 發布 Helper 到 VSIX 的 `Notifications` 子目錄。 |

主程式透過 process 啟動 helper，而不是在 Visual Studio process 內直接顯示 Windows App SDK Toast。

## 9. 執行流程

### 9.1 套件啟動與卸載

1. `CopilotStatusNotifierPackage` 在無方案或有方案時背景自動載入，切換至 Visual Studio 主執行緒並取得 `DTE2`。
2. Package 建立 `CopilotStatusNotifierController`。Controller 建構 Output Monitor、Source Adapter、Output Source Coordinator、State Core、通知元件與 250 ms `DispatcherTimer`。
3. `StartAsync` 取得 shell、建立 HWND provider 與三種通知通道，讀取及訂閱設定，然後建立 `CopilotPrimarySourceHost`。
4. 若初始 `copilotStatus.primarySource` 為 `harness`，Controller 先建立 Harness Primary coordinator；建立失敗則記錄並改用 Output。若為 `output`，Harness coordinator 維持 lazy，首次切到 Harness 才建立。
5. Primary Host 啟動 active coordinator 與 Timer。Output Primary 且 Shadow flag 啟用時，另外啟動 Harness／MEF Shadow；Harness Primary 時不啟動 Shadow。
6. Host 啟動後才訂閱 `copilotStatus.primarySource`，避免初始設定讀取與 runtime 切換互相競爭。
7. 套件卸載時，Controller 停止 Timer、取消事件與設定訂閱，釋放 Primary Host、Output／Harness coordinator、State Core、Shadow、通知通道及 Toast 註冊資源。

### 9.2 每 250 ms 的主要流程

```mermaid
sequenceDiagram
	autonumber
	participant Timer as DispatcherTimer
	participant Host as Controller
	participant Primary as PrimarySourceHost
	participant Source as Active SourceCoordinator
	participant Adapter as SourceAdapter
	participant Monitor as OutputMonitor / HarnessSource
	participant Parser as EventParser / EventMapper
	participant Core as StateCoreAdapter
	participant Reducer as StateMachine
	participant Notify as NotificationCoordinator
	participant Dispatch as NotificationDispatcher
	participant Shell as Shell and Toast Helper

	Timer->>Host: Tick
	Host->>Primary: Poll(foregroundForCompletion)
	Primary->>Source: Poll(foregroundForCompletion)
	Source->>Core: BeginPoll()
	Source->>Adapter: Poll(foregroundForCompletion)
	Adapter->>Monitor: Poll() / 接收觀察
	Monitor->>Parser: ParseLine / Map observation
	Parser-->>Monitor: CopilotEvent
	Monitor-->>Adapter: EventsReceived 或來源狀態
	Adapter-->>Source: generation + events/status

	loop 每個目前 generation 的 Primary 事件
		Source->>Core: Process(normalized event)
		Core->>Reducer: Process(CopilotEvent, isForeground)
		Reducer-->>Core: Diagnostic 或 TerminalReached
		Core-->>Source: snapshot + ordered outputs
		Source-->>Primary: TransitionReceived
		Primary-->>Host: TransitionReceived
		Host->>Host: PublishTransition()

		opt TerminalReached
			Host->>Notify: DispatchTerminal()
			Notify->>Dispatch: ShowToast()
			Dispatch->>Shell: 啟動 Toast Helper
		end
	end

	Host->>Primary: Tick(now, foregroundForCompletion)
	Primary->>Source: Tick(input)
	Source->>Core: Tick(input)
	Core->>Reducer: Tick(now, isForeground)
	Reducer-->>Core: outputs and snapshot
	Core-->>Source: CopilotStateCoreTransition
	Source-->>Primary: Tick transition
	Primary-->>Host: Tick transition
	Host->>Host: PublishTransition()

	opt 目前為前景且有未確認終態
		Host->>Primary: AcknowledgeTerminal(now, 1 second)
		Primary->>Source: AcknowledgeTerminal()
		Host->>Primary: GetSnapshot(now)
		Primary-->>Host: 更新後 snapshot
	end

	Host->>Notify: DispatchSnapshot(activity, isForegroundNow, settings)
	Notify->>Dispatch: SetOverlay()
	Notify->>Dispatch: SetFlash()

	opt ToastDecision = Notify
		Notify->>Dispatch: ShowToast()
		Dispatch->>Shell: 啟動 Toast Helper
	end
```

補充說明：

- Controller 每次 Timer Tick 會先 Poll 來源，再執行 State Core Tick。
- `Poll` 與 `Tick` 使用 completion 專用的前景條件：前一次與本次觀察都必須是前景；snapshot 通知則使用本次觀察到的 `isForegroundNow`。
- 一般事件 transition 透過 `TransitionReceived` 發布；`Tick` 的 transition 由 Coordinator 直接回傳，兩者最後都由 Controller 的 `PublishTransition` 處理有序 outputs。
- `Diagnostic` 輸出用於日誌；`TerminalReached` 輸出用於逐 session 終態通知。
- 若目前為前景且 snapshot 有未確認終態，Controller 會等終態至少顯示一秒後呼叫 `AcknowledgeTerminal`，再重新取得 snapshot。
- `IsRebuildPending` 為 true 時，Controller 抑制該 tick 的 terminal／snapshot 通知，並在 `finally` 呼叫 `CompleteRebuild()`；這避免 Primary 切換或 Reset 後重播通知。

### 9.3 Primary 切換流程

1. VS Unified Settings 發布 `copilotStatus.primarySource` 變更，`CopilotPrimarySourceSettingsStore` 更新目前值。
2. Controller 將要求排入 UI thread；`_pendingPrimarySource` 保存最新要求，`_primarySourceChangeInProgress` 序列化處理，快速連續切換不會並行執行。
3. 若目標是 Harness 且 coordinator 尚未建立，Controller 先建立並以 `SetHarnessCoordinator` 附加；建立失敗時保留 Output。
4. `CopilotPrimarySourceHost.SwitchTo` 停止目前 active coordinator、切換 active source、設定 `IsRebuildPending`，再啟動新 coordinator。
5. 新 coordinator 的 State Core 從空狀態開始；child coordinator generation 隔離舊來源回呼，inactive source 事件／狀態不轉發。
6. Harness 啟動失敗或執行中 `Unavailable` 時，Host 自動切回 Output；`SwitchTo(Output, reason)` 也可作為快速回退 API。
7. 切到 Harness 會停止既有 Shadow；回 Output 不自動重啟 Shadow。Output Primary 且 Shadow flag 啟用時，保留原 Shadow 行為。

## 10. Hosting／Composition 模組

Hosting 是 Visual Studio 與核心邏輯之間的組裝層。

| 檔案 | 功能與責任 |
| --- | --- |
| [Hosting/CopilotStatusNotifierPackage.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierPackage.cs) | `AsyncPackage` 進入點。背景自動載入、取得 `DTE2`、建立並啟動 Controller；套件卸載時釋放 Controller。 |
| [Hosting/CopilotStatusNotifierController.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierController.cs) | 組裝 State Core、Output／Harness coordinator、Primary Host、通知元件與 Timer。負責設定訂閱、Primary 切換、lazy Harness 建立、前景判斷、來源事件接收、終態處理、通知分派與卸載。 |
| [Hosting/CopilotObjectArraySettingsPrototype.cs](../CopilotStatusNotifier/Hosting/CopilotObjectArraySettingsPrototype.cs) | 定義 Visual Studio Extensibility 設定 contribution、前景／背景通知 ObjectArray、Debug Information、`primarySource` enum，以及通知／Primary／Debug 設定 store。 |
| [Hosting/CopilotStatusNotifierLog.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierLog.cs) | 將來源、事件、狀態、通知決策、設定與平台錯誤寫入 `Copilot Status Notifier` Output pane 與 ActivityLog；Debug Information 控制詳細診斷。 |

Hosting 不負責 Output 行的具體解析規則、session 狀態轉移，或 Overlay、Flash、Toast 的個別平台 API 細節。

## 11. 主要資料契約

| 契約 | 所在位置 | 用途 |
| --- | --- | --- |
| `CopilotEvent` | `State/CopilotEvent.cs` | Output parser／Harness mapper 與既有 reducer 使用的事件資料。 |
| `CopilotStateCoreEvent` | `State/CopilotStateCore.cs` | Source Coordinator 傳入 State Core 的標準輸入事件。 |
| `CopilotStateCoreTick` | `State/CopilotStateCore.cs` | 將目前時間與前景資訊傳入時間規則。 |
| `CopilotStateCoreTransition` | `State/CopilotStateCore.cs` | 封裝 snapshot 與有序 Diagnostic／TerminalReached outputs。 |
| `CopilotStatusNotifierSnapshot` | `State/CopilotStateMachine.cs` | 對外提供聚合活動、active session 數量、未確認終態與終態時間。 |
| `CopilotSourceEventsEventArgs` | `Monitoring/CopilotSourceContracts.cs` | 攜帶來源 generation 與一批 `CopilotEvent`。 |
| `CopilotSourceStatusEventArgs` | `Monitoring/CopilotSourceContracts.cs` | 攜帶來源 generation 與 Available／Reset／Unavailable 狀態。 |
| `CopilotNotificationPlan` | `Notifications/CopilotNotificationCoordinator.cs` | 封裝 Overlay 活動、Flash 開關與 Toast 決策。 |
| `CopilotPrimarySourceKind` | `Monitoring/CopilotPrimarySourceFeature.cs` | 表示 Output／Harness Primary 來源與設定值解析。 |

State Core 的輸出順序由 `CopilotStateCoreAdapter` 保留，讓日誌與終態通知維持 reducer 原本觀察到的順序。

## 12. Threading 與例外邊界

### 12.1 UI thread

以下操作目前要求在 Visual Studio UI thread 執行：

- DTE Output pane 與 TextDocument 存取。
- Source Adapter 與 Source Coordinator 的事件／狀態回呼。
- Controller 的 Timer、設定套用、Primary 切換與通知處理。
- Taskbar Overlay、Flash 與 Toast Controller。
- Visual Studio HWND 解析與主視窗標題取得。

程式使用 `ThreadHelper.ThrowIfNotOnUIThread()` 防護；需要從背景工作回到 UI thread 時，使用 `JoinableTaskFactory`。Harness／MEF callback 可能來自背景執行緒，Controller 透過 `DispatchShadow` 排入 UI thread。

State Core 與 reducer 本身不依賴 DTE 或 Windows API，但目前由 Hosting 在 UI thread 上驅動，不代表已設計成可從任意背景執行緒並行呼叫。

### 12.2 例外隔離

- Output I/O 例外與訂閱者例外分開處理。
- Output 事件與狀態逐訂閱者隔離。
- Adapter 與 Coordinator 在每位訂閱者呼叫前重新檢查 generation。
- 單一事件處理失敗不應略過同批後續事件。
- 單一通知通道失敗不應阻止其他通知通道。
- 來源 Reset／Unavailable 不會轉換成虛構的終態。
- Shadow dispatch、診斷、比較與終態確認例外均被隔離，不影響 Primary timer／pipeline。
- Primary 切換的啟動失敗會記錄；Harness 失敗回退 Output，Output 啟動失敗則停止 host 並清除 pending switch。

## 13. 診斷、資料保護與回放

- 延續現有 Debug information 開關與 `Copilot Status Notifier` Output pane；診斷只記錄狀態類別、事件種類、來源 ID／generation、時間、通知決策與執行結果、錯誤和去識別計數。
- 不記錄原始 Copilot Output 行、提示詞、回答內容、工具 arguments、請求本文或其他可能含使用者內容的 payload。例外資訊需檢查是否包含敏感資料後才記錄。
- Shadow 診斷使用獨立 State Core；session ID 僅保留截斷雜湊，不保存 prompt、回答、工具名稱／參數、request ID、inline answer 或原始 Output。
- 可選擇記錄**標準化且去識別**的事件供 Replay／Mock 測試；ID 使用測試替代值或不可回溯的識別方式，不保存真實對話內容。
- Replay 輸入需明確標示 `Origin=Replay`，不觸發 live Toast／Flash；可測試 reducer 與 Projection。Snapshot／Replay 邊界需要測試，確保歷史狀態不被誤當成新完成事件。
- 標準事件回放不能驗證 parser 是否漏解析或錯誤解析，因此每個來源仍需保留原始 parser fixture 測試；fixture 必須經去識別與內容清理，且不收錄對話內容。
- 診斷需區分「來源無資料」、「解析拒絕」、「事件隔離」、「狀態未變」、「通知被設定停用」及「平台執行失敗」，避免單一成功／失敗訊息掩蓋原因。
- Probe journal 含 prompt／工具參數／結果預覽，僅供本機 Exp 診斷；正式 Shadow 診斷不保存這些原始內容。

## 14. 測試策略與測試模組

### 14.1 測試策略

| 範圍 | 測試方式 | 重點案例 |
| --- | --- | --- |
| Source adapter | Parser fixture、來源契約測試、VS Exp 手動驗證 | 格式差異、半行／截斷、未知事件、重連、資源釋放、來源能力與實際行為一致 |
| Source Coordinator | 使用假來源的單元測試 | Primary／Shadow 不混寫、切換 generation、舊回呼拒收、Unavailable 不推定 Idle、snapshot 邊界 |
| State Core | 純單元測試與標準事件 Replay | 現有狀態判定回歸、多 session、交錯工具／等待、終態優先序、錯誤／取消確認、timeout、重複／亂序／無法歸屬事件 |
| Projection | 表格驅動測試 | 聚合優先序、Idle、逐 session／work 終態事件不被聚合遮蔽、來源健康不混淆工作狀態 |
| Notification Policy | 純單元測試 | 前景／背景設定矩陣、去重、持續等待、終態顯示時間、Flash 停止、Replay 不通知 |
| Dispatcher／整合 | Fake dispatcher + VS Exp 手動驗收 | 各通道獨立失敗、HWND 變更、工作列 API、Toast helper、套件卸載與來源重連 |
| Primary Host | 假 coordinator 單元測試 | 單一 active source、lazy Harness、切換／回退、generation 隔離、rebuild 通知抑制、快速切換序列化 |

測試應以 caller-visible 行為斷言輸出狀態、轉換或計畫，不只驗證方法被呼叫。以可替換時鐘測量門檻，不以 `Thread.Sleep` 代表時間正確性。每階段均需確認舊有功能規格案例仍通過，並將未完成的實機驗證標記為未驗證，而非假設成功。

### 14.2 測試專案與涵蓋範圍

測試專案為 [tests/CopilotStatusNotifier.Tests/CopilotStatusNotifier.Tests.csproj](../tests/CopilotStatusNotifier.Tests/CopilotStatusNotifier.Tests.csproj)，目標為 .NET Framework 4.8、MSTest 3.6.4，直接連結核心來源檔，並以 fake DTE／SDK stubs 測試邊界行為。MEF source 因相依 Copilot／Harness 組件，核心 TC-21～TC-23 已另以 Exp 實機驗證，TC-24～TC-26 則暫緩。

| 檔案 | 主要涵蓋範圍 |
| --- | --- |
| [tests/CopilotStatusNotifier.Tests/CopilotEventParserTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotEventParserTests.cs) | Output 行解析、session／tool／permission／replay 等事件格式。 |
| [tests/CopilotStatusNotifier.Tests/CopilotStateMachineTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotStateMachineTests.cs) | 狀態轉移、等待、終態、時間規則與 reset。 |
| [tests/CopilotStatusNotifier.Tests/CopilotMultiSessionTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotMultiSessionTests.cs) | 多 session 歸屬、等待投影、終態優先序與通知隔離。 |
| [tests/CopilotStatusNotifier.Tests/CopilotStateCoreParityTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotStateCoreParityTests.cs) | State Core adapter 與既有 reducer 的行為 parity、輸出順序與終態事件。 |
| [tests/CopilotStatusNotifier.Tests/CopilotSourceCoordinatorTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotSourceCoordinatorTests.cs) | 來源生命週期、generation、Primary／Shadow、狀態 reset、重入行為與資源釋放。 |
| [tests/CopilotStatusNotifier.Tests/CopilotPrimarySourceHostTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotPrimarySourceHostTests.cs) | Primary 切換、lazy Harness、fallback、generation 隔離、rebuild 與通知抑制邊界。 |
| [tests/CopilotStatusNotifier.Tests/CopilotHarnessEventMapperTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotHarnessEventMapperTests.cs) | Harness 觀察映射、session 替換、工具／權限／inline 關聯、取消與終態清理。 |
| [tests/CopilotStatusNotifier.Tests/CopilotHarnessShadowAdapterTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotHarnessShadowAdapterTests.cs) | Shadow adapter generation、健康狀態、dispatch 與資源釋放。 |
| [tests/CopilotStatusNotifier.Tests/CopilotHarnessShadowFeatureTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotHarnessShadowFeatureTests.cs) | Shadow feature flag 預設值與 accepted values。 |
| [tests/CopilotStatusNotifier.Tests/CopilotShadowDiagnosticsTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotShadowDiagnosticsTests.cs) | Shadow 診斷隱私、reducer 行為、差異偵測、終態計數與例外隔離。 |
| [tests/CopilotStatusNotifier.Tests/CopilotOutputMonitorIntegrationTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotOutputMonitorIntegrationTests.cs) | fake DTE、增量讀取、1-based offset、CRLF、截斷、快速清空／寫回與重連。 |
| [tests/CopilotStatusNotifier.Tests/CopilotNotificationCoordinatorTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotNotificationCoordinatorTests.cs) | 通知順序、通道例外隔離、終態 Toast、Toast 標題與 Dispatcher 生命週期。 |
| [tests/CopilotStatusNotifier.Tests/CopilotNotificationPolicyTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotNotificationPolicyTests.cs) | 通知設定、前景／背景政策、預設值、schema 遷移與 Toast 去重。 |
| [tests/CopilotStatusNotifier.Tests/CopilotP0ContractTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotP0ContractTests.cs) | P0 通知契約、來源健康與時鐘等基礎契約。 |
| [tests/CopilotStatusNotifier.Tests/TaskbarAttentionPolicyTests.cs](../tests/CopilotStatusNotifier.Tests/TaskbarAttentionPolicyTests.cs) | 持續／有限閃爍、停止閃爍與重複請求抑制。 |
| [tests/CopilotStatusNotifier.Tests/VisualStudioSdkStubs.cs](../tests/CopilotStatusNotifier.Tests/VisualStudioSdkStubs.cs) | 測試用 Visual Studio SDK、DTE 與 UI thread stubs。 |

### 14.3 最新驗證結果

完整 Release 測試：

```powershell
dotnet test tests\CopilotStatusNotifier.Tests\CopilotStatusNotifier.Tests.csproj -c Release --no-restore --nologo
```

Release VSIX 重建：

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe' 'CopilotStatusNotifier\CopilotStatusNotifier.csproj' /t:Rebuild /p:Configuration=Release /p:TargetFramework=vs18_12 /v:minimal /nologo
```

目前程式最近一次完整驗證結果：

- **305 passed**
- **0 failed**
- **0 skipped**
- 主專案建置成功
- Release VSIX Rebuild 成功
- 未出現 `VSTHRD010`

此結果是自動測試與建置證據，不代表 P3 真實 DTE／Exp、P5 Harness Primary 或暫緩 TC 已完成實機驗證。

## 15. 分階段實作紀錄

本章保留架構演進與各階段證據。歷史測試數字是該階段當時結果；目前整體結果以 [14.3 最新驗證結果](#143-最新驗證結果) 為準。

### 15.1 Phase 0：基準與契約確認

- 凍結現有規格、測試案例及當時人工驗證狀態；記錄來源格式與 API 版本基準。
- 將目標狀態、事件種類、錯誤／取消／timeout 規則整理成可引用的測試矩陣；不在此階段改變規則。
- 查核 Output、Brokered Service、Hook、Harness／MEF 的實際能力、生命週期及失效行為；對未驗證項目標為待驗證。

**完成條件：** 現況有可執行回歸測試基線；來源能力差異與未決風險列清楚。

**P0 第一增量（已完成）：** 新增 `CopilotToastCoordinator`、`CopilotSourceHealthTracker` 與 `ICopilotClock`，並以 `CopilotP0ContractTests` 覆蓋非終態 Toast、終態分流、設定套用去重、來源健康、保守 attribution、固定時鐘及權限輪詢邊界。現有 Visual Studio 實機驗收項目仍未因此視為完成。

**P0 來源實測補充（2026-12-24，已完成）：** 獨立 Probe VSIX 已在 VS 18 `18.13.1112.25693` 驗證內建 Copilot Chat：`ICopilotService` 與 hooks 無法觀察內建 Chat UI，MEF／Harness backend 訂閱可行；已確認 session 同 key 替換、工具確認、`ask_question`、取消與 null progress 等行為。此結果只適用於已測版本，正式 adapter 仍須做版本／能力檢查。

### 15.2 Phase 1：抽離通知決策與執行

- 先將 controller 中的前景／背景設定判斷及通道決策集中到純 `NotificationPolicy`。
- 將 Overlay、Flash、Toast 呼叫收斂到 dispatcher／既有平台 controller；保持原本呼叫順序和 UX。
- 加入 Fake dispatcher 測試設定矩陣、狀態去重、通道互不阻斷與終態通知一次性。

**完成條件：** 現有通知行為回歸一致；policy 可不啟動 VS 或 Windows 通知元件而測試。

**P1（已完成）：** `CopilotNotificationPolicy` 產生包含 Overlay、Flash 與 Toast 決策的 `CopilotNotificationPlan`；`CopilotNotificationCoordinator` 依既有順序透過 `ICopilotNotificationDispatcher` 執行，並隔離各通道例外。正式 adapter 重用既有工作列與 Toast controllers，不重寫平台整合。Fake dispatcher 測試涵蓋設定矩陣、Toast 去重、通道順序與故障隔離、reset、終態設定及逐 session 一次性通知；完整 CLI 測試與主 VSIX 建置通過。Visual Studio Experimental Instance 的實際 Toast、Flash、Overlay ownership 與重疊 session 驗收仍待完成。

**P1 後續審查修正（2026-12-21，已完成）：**

1. **Toast 標題改為延遲取得。** `CopilotNotificationCoordinator` 新增 `Func<string>` 標題多載，只在 Toast 決策為 `Notify` 且 helper 可用時，於 Toast 通道的例外邊界內讀取標題。Controller 透過有 UI-thread guard 的 `GetVisualStudioTitle` 提供 Caption；Toast 停用、重複抑制或 helper 不可用時不讀取 DTE，Caption 失敗也不會中斷 Overlay／Flash。
2. **Output 來源與訂閱者例外邊界已分離。** `CopilotOutputMonitor.Poll` 將 `EventsReceived` 移出來源 I/O 的 `try/catch`，訂閱者例外只記錄 event dispatch 錯誤，不再觸發 `SourceUnavailable`。Controller 也隔離單一事件的 transition 發布失敗，避免略過同批後續事件。

新增 lazy title 設定／去重／helper 不可用／DTE 例外測試，以及直接執行正式 Output monitor 的訂閱者例外與同批多 session Toast 失敗整合測試。當時完整 CLI 測試為 **124 passed、0 failed、0 skipped**，主 VSIX Release 完整重建成功且未出現 `VSTHRD010`。兩項問題原本由程式呼叫鏈審查發現，尚未在 Visual Studio Experimental Instance 重現；實際 Toast、Flash、Overlay ownership 與重疊 session 驗收仍待完成。

### 15.3 Phase 2：明確化 State Core 輸入與輸出

- 定義標準化事件、Store snapshot、transition 和 `Tick` 邊界；將現有 parser／attribution 輸出轉接至此契約。
- 以 adapter／wrapper 包住既有 `CopilotStateMachine`，先維持它是正式規則實作；將時間依賴改為可注入時鐘。
- 逐步把通知副作用移出狀態處理流程；使用同一 Store 狀態供聚合與逐 session 終態投影。

**完成條件：** 舊、新入口輸出的 snapshot／transition 在固定事件序列下相同；沒有通知或 VS SDK 依賴滲入核心。

**P2（已完成）：** 新增 `CopilotStateCoreEvent`、`CopilotStateCoreTick`、`CopilotStateCoreTransition` 與 `ICopilotStateCore`，由 `CopilotStateCoreAdapter` 包住既有 `CopilotStateMachine`，不重寫正式狀態規則。Controller 透過 Source Coordinator 提供的 core boundary 處理 poll、event、Tick、snapshot、terminal acknowledgement 與 reset，並在 reducer 外依序發布 diagnostic／terminal outputs；通知仍由 P1 coordinator 執行，核心沒有通知或 VS SDK 依賴。`CopilotStateCoreParityTests` 以固定時鐘比對舊／新入口的 snapshot、ordered outputs、replay、quarantine、多 session、等待、timeout、reset 與 session reuse，並驗證 event metadata round-trip。當時完整 CLI 測試為 **119 passed、0 failed、0 skipped**，主 VSIX 建置成功；Visual Studio Experimental Instance 的實機驗收仍待完成。

**P2 後續整合（已完成）：** 合併 `10-debugger_wait` 後，`CopilotStateCoreEvent` 與 adapter 曾補上 `IsUserActionWait` 雙向映射，避免正式 Controller 路徑遺失 `debugger_wait`／`WaitUI` metadata；新增 State Core WaitUI parity 回歸測試。合併當時完整 CLI 測試為 **135 passed、0 failed、0 skipped**，主 VSIX Release 完整重建成功且未出現 `VSTHRD010`；Visual Studio Experimental Instance 的實機驗收仍待完成。後續已將該欄位整合為下節的型別化工具資料。

### P2 後續：同類事件與通知的擴充性（已實作，實機驗收待完成）

**目的：** 預期未來會出現更多偵測事件，但不同事件可能表示相同的使用者需求。先依已驗證的語意分類，再重用現有等待生命週期、聚合狀態與通知政策；不因新增工具名稱或來源事件就自動新增使用者可見狀態、通知列或通知種類。本增量不改變現有七種可設定狀態及其 UX，也不引入通用規則引擎。

**分類與邊界：**

1. 來源 adapter／parser 依已驗證的來源格式，將事件轉換為有型別的核心語意；例如 `ask_question` 對應回答類工具，但工具開始本身不進入等待，須收到對應 `QuestionsAsked` 事件；精確工具名 `debugger_wait` 且 `waitMode=WaitUI` 才對應使用者操作類等待。未知工具或未驗證模式不得猜測成等待；工具參數、對話及原始 Output 不進入核心事件或持久化診斷。
2. 同類事件若有相同的等待語意及呈現需求，應共用顯示狀態與通知設定；只有需要使用者分辨、獨立配置或不同優先序時，才新增可見狀態。相同呈現不代表不同事件可以共用解除條件：各等待仍須依 session、工具呼叫或請求的可靠識別碼獨立追蹤與解除。
3. 工具呼叫識別碼、名稱與等待類型應作為不可變的型別化資料整體傳遞，避免新增欄位時在來源事件、State Core 與 adapter 的轉換或複製中遺失。來源無法可靠提供的語意保持未知，不假造歸屬或終態。
4. 核心應從同一組 session 等待資訊判斷是否防止逾時，以及哪些等待已達顯示門檻；兩者不能等同。權限／計畫等待在確認前即防止逾時，但必須經過至少 1 秒且額外 4 次 `BeginPoll()` 才能顯示為 Waiting for permission，也不能遮蔽已可顯示的其他等待。
5. 保留聚合順序 Waiting for permission > Waiting for an answer > Waiting for user action > Working；高優先等待解除後，仍存在的低優先等待應重新顯示。無 active session 時維持 Failed > Cancelled > Succeeded；終態 Toast 仍逐 session 發送，Overlay → Flash → Toast 的順序與通道錯誤隔離不變。

**實作與已知限制：**

- `CopilotToolCall` 與 `ToolWaitKind` 將識別碼、工具名稱及等待語意一起經事件複製和 State Core adapter 傳遞；各 session 分別追蹤工具、回答、使用者操作及權限等待。重複開始事件不重建等待或重設權限確認時鐘，完成事件只解除可識別的對應項目。
- 工具與權限識別碼的索引可記錄多個 session；只有唯一 owner 時才以該識別碼歸屬，無其他可靠歸屬且結果模糊時沿用 quarantine。明確 session 或既有 envelope／root context 仍優先。非活動 session 的開始事件不寫入即時工具／請求索引；重播使用獨立的暫時索引，結束時清除，不污染即時索引。
- `QuestionsAsked` 來源事件只有 session ID，沒有可靠工具 ID：目前以最後一個尚未等待的問題作最佳努力匹配，否則建立匿名等待，多候選時無法保證精確。未知 ID 的完成事件只有在唯一未完成候選為匿名問題時才 fallback。實際 Output 是否發出 `QuestionsAsked` 仍待確認。

**通知設定與擴充：**

- `CopilotNotificationStateDefinitions` 集中穩定英文鍵、資源名稱、順序、引入版本、前景／背景預設值及持續閃爍類型；設定 UI 靜態宣告與執行期共用常數，平台圖示和文案仍由平台層負責。
- 遷移只接受已知完整版本：v1 六列或 v2 七列，另可包含一個相容用的舊 `Idle` 列。前景與背景兩表均驗證通過後才寫入；保留舊選擇及相對順序，僅新增缺少的新狀態預設並移除舊 `Idle`。重複、未知、缺漏或無效列會回報且不覆寫；重複遷移不再產生變更。
- Visual Studio 設定 contribution 必須可在編譯期求值，無法直接動態列舉定義。新增狀態仍須加入共用定義、schema version、靜態 enum 與前／背景陣列、在地化資源及所有受支援舊版的遷移測試；僅增加執行期定義不會自動更新設定 UI。

**自動驗證與待辦：** 已加入 Output 到 parser、State Core adapter、snapshot 的整合測試，以及多 session、重播、識別碼衝突、重疊等待、確認門檻、同類通知去重與設定遷移回歸測試。當時完整 CLI 測試為 **156 passed、0 failed、0 skipped**，Visual Studio 主專案建置及 Release VSIX 重建成功，未出現 `VSTHRD010`。Overlay、Flash、Toast、實際 `WaitUI`、真實 Output 與多視窗行為仍須在 Visual Studio Experimental Instance 個別驗收。

### 15.4 Phase 3：正式化 Output Source adapter 與健康管理

- 將 Output 讀取、phase／replay 判定、解析、歸屬和來源健康訊號封裝為一個 adapter；Source Coordinator 管理啟停與 generation。
- 以契約測試驗證 reset、unavailable、重連、去重、隔離及 shadow／replay 不產生通知。
- 當時仍由 Output 作為唯一 Primary，避免遷移架構與切換來源同時發生。

**完成條件：** Output adapter 可獨立測試；來源中斷不會偽造終態；套件卸載可解除所有來源資源。

**實作與驗證：** `CopilotOutputSourceAdapter` 封裝 `CopilotOutputMonitor`、來源事件與健康追蹤，不直接持有或操作 `ICopilotStateCore`；`CopilotSourceCoordinator` 統一持有核心，負責 Start／Stop／Poll、BeginPoll、事件 Process、Tick、snapshot、terminal acknowledgement、reset 與 Dispose，以及 Primary／Shadow 路由和 generation。Coordinator 在事件進入 State Core 前驗證 generation，舊 generation 與 Shadow 事件不會更新正式狀態；來源 status 也經同一路由。reset／unavailable 只清除 projection，不偽造終態；重連從目前 Output 尾端開始，避免 backlog 重播。事件與狀態發布均逐一隔離訂閱者例外，狀態回呼不再位於來源 I/O 例外邊界內。卸載時解除 monitor 訂閱並由 Coordinator 釋放 State Core。當時 Shadow 僅提供隔離契約，尚未接入替代來源或差異比較。完整 CLI 測試為 **176 passed、0 failed、0 skipped**，包含重啟後重新發布 Available、截斷與快速替換後首批事件、CRLF 追加、同批事件發布失敗、狀態回呼例外隔離及重入世代隔離的回歸測試；主專案及 Release VSIX 重建成功，未出現 `VSTHRD010`。

**P3 後續審查與修正（2026-12-21，程式已完成，實機驗收待完成）：**

1. **高：DTE offset 與測試替身的基底不一致——已修正。** `CopilotOutputMonitor.ResetReader()` 改用 1-based 起點，符合 `EditPoint.MoveToAbsoluteOffset` 的文件契約；整合測試 fake `TextDocument` 同步使用 1-based、轉換 `GetText` 範圍並拒絕非法 offset。截斷後第一批新事件已有回歸測試，但真實 DTE 行為仍須在 Experimental Instance 驗證。
2. **中：同批事件的發布例外可能略過後續事件——已修正。** `CopilotSourceCoordinator.OnAdapterEventsReceived` 逐事件隔離核心處理例外，`TransitionReceived` 逐訂閱者隔離發布例外；第一筆發布失敗時第二筆仍更新核心，終態只通知一次，並記錄 `Copilot source transition dispatch` 錯誤。
3. **中：狀態回呼仍位於來源 I/O 例外邊界內——已修正。** Available／Reset／Unavailable 先由 monitor 暫存，離開來源 I/O `try/catch` 後再發布；各狀態訂閱者及事件訂閱者分別隔離例外，避免訂閱者的 `COMException` 觸發錯誤的 `MarkUnavailable`。三種狀態與多訂閱者情境均有回歸測試。
4. **設計債：State Core 生命週期責任與目標邊界不完全一致——已收斂。** `CopilotSourceCoordinator` 統一持有並操作 State Core 的 BeginPoll、Process、Tick、snapshot、terminal acknowledgement、reset 與 Dispose；`CopilotOutputSourceAdapter` 不再接收核心或處理核心事件，Controller 也不再直接呼叫核心。正式狀態規則仍由既有 `CopilotStateMachine` 與 `CopilotStateCoreAdapter` 負責，未重寫 reducer。

上述四項均已完成程式修正與自動回歸；該次驗證為 **167 passed、0 failed、0 skipped**，主專案及 Release VSIX 重建成功且無 `VSTHRD010`。

**P3 二次審查與修正（2026-12-21，程式已完成，實機驗收待完成）：**

1. **中：Output 清空後快速寫回可能漏讀——已修正。** `CopilotOutputMonitor` 保存已讀尾端最多 256 個 DTE offset 位置的 FNV-1a 雜湊與起始／結束 offset，不保存原始 Output。每次 Poll 在文件尾端未縮短時也比對錨點，因此當錨點內容改變時，等長替換及從舊 offset 開始的變長替換都會觸發 Reset；偵測替換的該次 Poll 不直接發布新事件，下一次 Poll 才從 1-based 起點讀取首批新內容。等長與變長案例均有回歸測試，變長案例也驗證終態只通知一次。此錨點是實務上的替換偵測，不是完整文件版本機制；真實 DTE 的快速清空／寫回仍待 Experimental Instance 驗證。
2. **低：回呼中重啟來源後仍發布舊世代回呼——已修正。** `CopilotSourceCoordinator` 在每位 transition／status 訂閱者呼叫前重新檢查 generation。第一位訂閱者在回呼中 Stop／Start 後，後續訂閱者不會收到舊世代資料，新世代回呼仍可正常發布；兩種回呼均有重入回歸測試。
3. **低：Adapter 訂閱者例外可能阻斷同層訂閱者——已修正。** `CopilotOutputSourceAdapter` 的 EventsReceived／StatusChanged 使用 invocation list 逐一發布並隔離例外，錯誤分別記錄於 `Copilot source adapter event dispatch` 與 `Copilot source adapter status dispatch`；事件與狀態各有一個 Coordinator 仍收到資料的回歸測試。Controller 的 projection 清除責任註解也同步改為 Coordinator。

第二輪修正後完整 Release 測試為 **173 passed、0 failed、0 skipped**，主專案及 Release VSIX 重建成功且無 `VSTHRD010`。這些結果不代表真實 DTE 或 Visual Studio Experimental Instance 驗收已完成，待辦與後續驗收記錄於 [TODO.md](../TODO.md)。

**P3 三次審查與修正（2026-12-21，程式已完成，實機驗收待完成）：**

1. **高：DTE newline offset 與 .NET 字串長度混用——已修正。** DTE 將 CRLF 等 newline sequence 視為一個 offset 位置，但 `GetText()` 回傳的 .NET 字串可能包含兩個 UTF-16 code units。`CopilotOutputMonitor` 現在保存錨點的 DTE 起始／結束 offset，重新讀取同一 DTE 範圍並比對實際文字雜湊，不再以 `string.Length` 反推 DTE 起點。整合測試 fake `TextDocument` 模擬此契約，新增連續 CRLF 追加及 idle poll 不 Reset、不重播事件的回歸測試。錨點仍不是完整文件版本機制，真實 DTE 的換行與快速清空／寫回行為仍待 Experimental Instance 驗證。
2. **低：Adapter 直接訂閱者仍可能收到舊世代回呼——已修正。** `CopilotOutputSourceAdapter` 在 EventsReceived／StatusChanged 的每位訂閱者呼叫前重新檢查 generation；第一位訂閱者在回呼中 Stop／Start／Dispose 後，後續訂閱者不會收到舊世代資料。測試也驗證重新 attach 後新世代事件與狀態仍能發布。

第三輪修正後完整 Release 測試為 **176 passed、0 failed、0 skipped**，主專案及 Release VSIX 重建成功且無 `VSTHRD010`。真實 DTE 與 Visual Studio Experimental Instance 驗收仍未完成。

**2026-12-28 範圍決策：** P3 真實 DTE／Exp 驗收本階段跳過。Output 清空／截斷後第一批事件、CRLF、快速清空／寫回、重連及狀態回呼例外邊界仍只有 fake DTE／自動契約證據，未完成實機驗證；此項目原阻擋 P5，其後由使用者明確覆寫 gate 先進入 P5，未驗證狀態不變。

### 15.5 Phase 4：新增 Harness／MEF 替代來源的 Shadow 驗證

**目前狀態：** 程式實作與自動測試已完成，正式 VSIX 已接入預設關閉的 Harness／MEF Shadow 管線；Output 仍是預設 Primary，P5 實驗性 Harness Primary 尚待 Exp 驗證。P4 當時完整 CLI 測試為 **284 passed、0 failed、0 skipped**，主專案與 VSIX 建置成功，未出現 C# 或 `VSTHRD010` 警告。TC-21 並行 sessions、TC-22 Chat 視窗 reopen／session 替換與 TC-23 冷啟動／歷史 hydration replay／真實送出已通過；TC-22 未觸發訂閱釋放／重建。TC-24～TC-26 與 P3 真實 DTE／Exp 驗收已於 2026-12-28 暫緩，TC-27 待 VS／Copilot 更新後回歸。TC-19 一般回應取消暫緩，TC-20 工具執行失敗因工具失敗不等同回合失敗而跳過，均不列入 P4 gate。P5 已於 2026-12-28 由使用者明確覆寫 gate 啟動實驗性實作；Output 仍是預設 Primary，未完成項目不視為通過。

- 僅在已驗證的 Harness／MEF 契約與版本上，以預設關閉的 feature flag／內部設定接入 adapter；Brokered Service／Hook 不作為內建 Chat 的 P4 來源。
- Adapter 必須唯讀，處理 backend／session source 探索、dehydrated session 同 key 替換、重新訂閱、null progress、取消／Dispose、健康狀態與 generation；不得呼叫 `Respond(...)` 等會改變 Copilot 行為的 API。
- Shadow 狀態只產生去識別差異診斷；與 Primary 不一致時保留證據，不自動「投票」或覆寫正式狀態，不寫入正式 Store，也不觸發 Overlay、Flash 或 Toast。
- **取消狀態已知限制（2026-12-24，暫緩）：** 一般 Stop／取消主要由使用者觸發，產品優先度較低。`c.log`／`cn.log` 顯示 CLI Backend 已有 `Send cancellation observed`／`AbortEvent`，Primary 正確進入 `Cancelled`；MEF Shadow 僅觀察到 responding start／activity／stop，沒有 abort observation，可能停留 Busy 後才收斂 Idle，且沒有 `ShadowTerminal`。P4 暫不要求 Shadow 重現 `Cancelled`，也不把 `RespondingStopped` 推測為取消；若未來確認 MEF 無穩定取消訊號，將評估自 Shadow 能力與差異比較移除此狀態。Primary 的 `Cancelled` 行為不變。
- **工具失敗語意排除（2026-12-24，TC-20 跳過）：** Agent 的單一工具呼叫失敗通常是可恢復的局部事件，可能重試、改用其他工具或繼續回答，最後仍成功；因此不要求 Shadow 以工具失敗進入 `Failed`，也不新增使用者通知。觀察層仍保留工具完成／失敗事件以結束等待與診斷，但不得誤判為回合失敗；只有整個回應明確失敗時，才由 response-level 訊號判定 `Failed`。P4 不獨立實測此案例。
- **歷史 hydration replay 邊界（2026-12-24 修正；2026-12-28 TC-23 複測通過）：** 開啟歷史 Chat 時，新的 `CopilotSdkSession` 會非同步重播 persisted events；原本只包住同步 `ChatEvents.Connect` snapshot 的 `_isInitialReplay` 無法涵蓋這段 replay，造成舊 responding／工具／權限被誤判為 live。非 transcript session 現先等待公開 `IBackendSessionHistoryReadiness.EnsureHistoryReadyAsync`，就緒後才建立 `IsResponding`、`LastActivity` 與 `ChatEvents` 訂閱；`IBackendChatToolCall.IsReplayed` 工具呼叫整段略過，confirmation／user-input 初始狀態只接受 `Pending`。`IsTranscript` 的 dehydrated legacy session 不等待啟用，避免永久輪詢。最新 `ms1.log`／`ms2.log` 顯示 history gate `waiting`／`ready` 後重播 76 個 persisted events，期間無 `ShadowDiff`；真實送出仍正常，最終回到 `Idle/0/False`。resume 時的 permission observation 未建立 active turn、未改變 Shadow 狀態，列為非 gating 註記。
- **P3／P4 驗證範圍決策（2026-12-28）：** P3 真實 DTE／Exp 驗收、TC-24 登入／登出、TC-25 停用／卸載與 TC-26 soak 本階段跳過。TC-24 明確不驗證未登入狀態，logout→login round-trip 亦未執行；TC-25 不宣稱真實 VS 停用／卸載清理解；TC-26 不作長時間記憶體、控制代碼或訂閱累積結論。這些項目均未通過；使用者其後明確覆寫 gate 先進入 P5，但 P5 實機完成條件仍須補齊。
- **Copilot 18.13 編譯參考邊界：** VSIX 專案參考 Copilot 擴充根目錄的 `Microsoft.VisualStudio.Copilot.Core.dll`（`net472`），不可參考 `Conversations.Service` 底下供 .NET 10 ServiceHub 使用的同名組件，否則 .NET Framework VSIX 會出現 CS1705。兩者 assembly identity 同為 `Microsoft.VisualStudio.Copilot.Core, Version=18.13.0.0.0`，根目錄組件包含所需公開 Harness 契約。
- 正式診斷不得保存 prompt、回答、工具參數、inline answer content 或原始 Output；Probe journal 僅限 Exp 測試，不得直接搬入正式 adapter。
- 以 fake Harness 契約測試覆蓋 session 替換、重複／亂序事件、null progress、generation 與資源釋放，再逐案例驗證多 session、等待狀態、錯誤、歷史 snapshot、登出、VS 升級及 listener 生命週期；一般回應取消（TC-19）暫緩，工具失敗（TC-20）不列為獨立案例。
- 保留 Output Primary 與 fallback；Harness／MEF 契約或訂閱失效時只降級 Shadow 健康狀態，不影響正式通知。

**實作與自動驗證：**

- `CopilotHarnessObservation` 定義去識別觀察契約；`CopilotHarnessEventMapper` 將回應、工具、權限、inline request 與 session 生命週期轉成標準事件，並處理 `ask_question` 的 tool／inline 關聯、synthetic input wait、session 替換與終態清理。
- `CopilotHarnessMefObservationSource` 以唯讀方式探索 `ICopilotBackend`／`ISessionSource`，處理同 key session 替換、歷史 replay、null progress、inline request `State` 與逐來源 `SessionsReady` 聚合／恢復；非 transcript session 經 `HarnessHistoryReadinessGate` 等待歷史就緒後才訂閱，並以 `HarnessObservationPolicy` 過濾 replayed tool 與非 `Pending` 初始 confirmation／user-input；不訂閱會改變 Copilot 行為的 API。
- `CopilotHarnessShadowAdapter` 提供 generation 隔離、健康狀態與資源釋放；`CopilotHarnessShadowFeature` 以 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW` 控制，僅接受 `1`、`true`、`yes`、`on`（不分大小寫），預設關閉。
- `CopilotShadowDiagnostics` 使用獨立 Shadow State Core 產生去識別差異診斷；session ID 僅保留截斷雜湊，不保存 prompt、回答、工具名稱／參數、request ID、inline answer 或原始 Output。Shadow 事件只經 `ShadowEventsReceived` 暴露，不進入正式 State Core，也不觸發 Overlay、Flash 或 Toast。
- Controller 將 Shadow 工作排入 UI thread，並隔離 dispatch、診斷、比較與終態確認例外，避免 Shadow 失敗形成未觀察工作或影響 Primary timer／pipeline。
- 自動測試涵蓋 mapper 生命週期與關聯、adapter generation／健康／dispose、feature flag、診斷隱私與 reducer 行為、Coordinator Shadow 隔離，以及 history gate 重試／取消／永久失敗、replayed tool 過濾與初始 `Pending` 政策；MEF source 因相依 Copilot／Harness 組件，仍須以 Exp 實機補足驗證。

**完成條件：** 能力覆蓋、漏失／誤報、失效恢復及效能風險達到專案明確設定門檻，且監測不改變 Copilot 行為。核心 Exp 範圍以 TC-21～TC-23 收斂；TC-19、TC-20 依上述決策暫緩／跳過，TC-24～TC-26 於 2026-12-28 暫緩，均不阻塞本階段核心 P4 收尾，但也不得視為通過。TC-27 仍待更新後補測；P3 真實 DTE／Exp 驗收同樣暫緩。若未來恢復完整 gate，須補齊上述項目；P5 已由使用者覆寫 gate 啟動，但不得視為完成。

### 15.6 Phase 5：受控 Primary 切換（選擇性；2026-12-28 使用者覆寫 gate 啟動）

- 原 gate 要求 Phase 4 通過且 P3 真實 DTE／Exp 驗收完成；使用者於 2026-12-28 明確覆寫，先進行實驗性 P5。此決策不改變 P3／TC-24～TC-26 未驗證事實，也不滿足下方完成條件。
- VS 內建選項 `copilotStatus.primarySource`（Output／Harness，預設 Output）提供明確來源設定；設定變更即時生效，Harness coordinator 於首次需要時建立。`CopilotPrimarySourceHost` 只啟動一個 authoritative coordinator；inactive source 的事件／狀態不轉發。
- 切換時停止舊來源、啟動新來源並重置 State Core；generation 由 child coordinator 隔離。`IsRebuildPending` 讓 Controller 在切換／Reset 後的第一個 rebuild tick 抑制 terminal／snapshot 通知，並重置通知狀態。
- Harness 啟動失敗或執行中 `Unavailable` 自動回退 Output；`SwitchTo(Output, reason)` 提供快速回退 API，VS 選項也可直接切回 Output，無需重啟。Harness Primary 時不啟動 Shadow；Output Primary 且 Shadow flag 啟用時保留原 Shadow 行為。程式化切換至 Harness 會停止既有 Shadow；回退 Output 不自動重啟 Shadow。
- 至少經過一段實際使用期及 VS／Copilot 更新回歸後，才考慮調整預設來源。

**版本與設定整合：** P5 已合併回 **0.4.0**，不另設 0.5.0 版本線。Primary 控制不使用環境變數，而是透過 VS 內建 Unified Settings 的 `copilotStatus.primarySource`；`RequiresRestart = false`。`CopilotPrimarySourceSettingsStore` 發布設定變更，Controller 以 pending／in-progress 機制序列化快速切換。

**目前狀態：** 程式與自動測試已完成，完整 Release 測試 **305 passed、0 failed、0 skipped**，主專案與 VSIX 建置成功；尚未在 Experimental Instance 驗證 Harness Primary 的實際狀態／通知、切換／回退不重複通知與不保留錯誤狀態，因此 P5 仍為實驗性、未完成。

**完成條件：** 新 Primary 的能力及穩定性實測通過，切換／回退不重複通知、不保留錯誤狀態，且有版本支援與診斷說明。

## 16. 全域驗收條件

- 現有七種可設定狀態、Idle 清除、多 session 聚合順序、終態逐 session 通知及前景／背景策略皆有回歸測試。
- Source、State Core、Projection、Notification Policy 的依賴方向符合本文件；平台與 VS SDK 呼叫只在 adapter／host／dispatcher 邊界。
- 任一來源失效或格式未知時，不推定成功、取消或已知 Idle；目前相容政策可清除視覺投影，但來源健康須獨立診斷，恢復時能安全重新同步。
- Primary／Shadow／fallback 有明確權威性；舊 generation 事件不能污染新狀態；重複事件不重複產生終態通知。
- 各通知通道互相隔離，失敗可觀測，停止與重啟生命週期有測試。
- 標準事件及診斷不包含原始對話、回答、工具參數或原始 Output 行；Replay 不補送 live 通知。
- 單元測試可在不啟動 Visual Studio 的情況下驗證核心規則；平台效果另於 Visual Studio Exp 驗收並記錄版本／結果。
- 文件、能力清單及支援狀態與實際驗證一致；未驗證功能不得標示為穩定支援。

## 17. 目前完成邊界

| 項目 | 狀態 |
| --- | --- |
| P0：通知契約、來源健康、可注入時鐘 | 已完成 |
| P1：通知政策、通知協調器、Dispatcher | 已完成 |
| P2：State Core 契約、adapter、parity 測試 | 已完成 |
| P3：Output Source Adapter、Source Coordinator、生命週期與 generation | 程式與自動測試已完成；真實 DTE／Exp 驗收於 2026-12-28 暫緩 |
| 多 session、等待狀態、終態通知與設定遷移 | 已完成 |
| Output 截斷、CRLF、快速清空／寫回與重入防護 | 已完成程式與自動測試修正；真實 DTE 行為未實機驗證 |
| P4：Harness／MEF Shadow adapter、去識別診斷與自動測試 | 程式與自動測試已完成（當時 284 passed）；TC-21～TC-23 核心 Exp 通過，TC-24～TC-26 暫緩，TC-19 暫緩、TC-20 跳過 |
| P5：受控 Primary 切換 | 實驗性程式與自動測試已完成（305 passed）；使用者覆寫 gate 啟動，Output 仍為預設，Harness Primary／切換回退尚待 Exp 實機驗證 |
| Shadow 替代資料來源 | 已接入，預設關閉；僅診斷，不影響 Primary |
| 多來源融合或來源差異比較 | Shadow 差異診斷已實作；Primary 切換已由 `CopilotPrimarySourceHost` 實作，來源融合仍未實作 |
| 新的非 Output 資料來源 | Harness／MEF Shadow 與 opt-in Harness Primary 已實作；Brokered Service／Hook 不適用內建 Chat UI |

目前的主要限制：

- 正式狀態預設仍依賴 `GitHub Copilot` Output 文字格式，格式變更會影響 parser。
- P5 可在 VS 內建選項 `copilotStatus.primarySource` 選 Harness opt-in 改用 Harness Primary；設定變更即時生效，Harness coordinator 於首次需要時建立。此模式尚未完成 Exp 實機驗證，不得視為穩定支援。Harness 啟動失敗或 `Unavailable` 會自動回退 Output，快速回退 API 為 `SwitchTo(Output, reason)`，VS 選項也可直接切回 Output。程式化切換至 Harness 會停止既有 Shadow；回退 Output 不自動重啟 Shadow。
- Primary 切換／Reset 後的第一個 rebuild tick 會抑制 terminal／snapshot 通知並重置通知狀態；inactive source 的事件／狀態不會進入 authoritative State Core。
- 重新附加 Output pane 時不會讀取離線 backlog。
- Output 錨點不是完整文件版本機制，極端情況下相同內容的替換仍可能無法辨識。
- 真實 DTE 的 CRLF、快速清空／寫回、重連，以及 Experimental Instance 的通知、等待與多視窗行為仍需手動驗收；P3 真實 DTE／Exp 驗收已於 2026-12-28 暫緩，未驗證項目不得視為通過。
- Harness／MEF 是內部、版本相依 API；Shadow 預設關閉。TC-21 並行 sessions、TC-22 Chat 視窗 reopen／session 替換與 TC-23 冷啟動／歷史 hydration replay／真實送出已通過；TC-22 未觸發訂閱釋放／重建。TC-24～TC-26 已於 2026-12-28 暫緩，TC-27 待 VS／Copilot 更新後回歸。
- VSIX 編譯參考 Copilot 擴充根目錄的 `Microsoft.VisualStudio.Copilot.Core.dll`（`net472`）；`Conversations.Service` 下的同名組件是 .NET 10 ServiceHub 用，直接參考會造成 CS1705。
- Shadow 暫不支援一般回應取消（TC-19）：MEF observation source 沒有可用的 abort 訊號；Primary 的 `Cancelled` 不受影響，P4 暫不以此阻塞，未來可評估自 Shadow 移除此狀態。
- 工具執行失敗（TC-20）不列為 Shadow 獨立狀態案例：單一工具失敗可由 agent 恢復，不等同回合 `Failed`；僅保留觀察與防誤報語意。
- Probe journal 含 prompt／工具參數／結果預覽，僅供本機 Exp 診斷；正式 Shadow 診斷不保存這些原始內容。
- Toast Helper 依賴 Windows App SDK，通知平台支援範圍與註冊狀態需在實機確認。
- `SetThumbnailTooltip` 不列為現行功能。

## 18. 風險與待決策事項

| 項目 | 風險／未決問題 | 建議處理 |
| --- | --- | --- |
| Copilot 來源穩定性 | Output 格式與 Harness／MEF 內部 API 都可能改變；Brokered Service／Hook 對內建 Chat UI 不可見 | 來源能力版本化、保留 Output 基準、升級後重驗；不預設新 API 優先 |
| Harness／MEF 生命週期與行為影響 | dehydrated session 同 key 替換可能造成漏事件；誤用 `Respond(...)` 等 API 可能改變 Copilot 行為 | 唯讀 adapter、替換後重新訂閱、成對釋放資源、版本／能力檢查與 Exp 回歸 |
| Snapshot／歷史同步 | 服務初次訂閱可能回放目前互動，與 Live transition 混淆 | 明確 Origin 與同步邊界；Snapshot 只重建狀態、不補發 Toast |
| Session 與 Work 粒度 | 不同來源可能將一次工作定義為 session、request 或 turn | 標準契約允許能力差異；僅有可靠識別時建立 Work，避免假裝跨來源一對一對應 |
| 來源失聯時呈現 | 保留舊狀態可能顯示過期忙碌，清除又可能像 Idle | 將健康度／資料新鮮度納入診斷；明確決定 UI 行為、提示時機與重新同步後再驗收 |
| 多個 VS 視窗 | 工作列 HWND、Copilot session 與套件生命週期的歸屬可能不同 | Host 需明確定義視窗範圍；沿用 HWND 重新解析與多視窗實測要求 |
| 遷移範圍 | 一次重寫大型狀態機會增加回歸風險 | 使用 adapter 包裝、逐階段比對輸出；每一階段可獨立回退 |
| 測試事件資料 | 真實 Output 可能含敏感內容 | fixture 去識別、最小化及審核；不把原始日誌納入一般 replay artifact |
| Primary 切換 | 切換時可能重複通知或保留錯誤狀態；Harness 內部 API 版本相依 | 維持 Output 預設、rebuild 通知抑制、自動回退與 Exp 驗證；未驗證前不宣稱穩定 |

仍需決定：來源失聯時 UI 是否提供獨立的「狀態未知」提示；替代來源 Shadow 的觀測門檻與期間；Primary 切換時採 snapshot 重建或清空後等待 live 事件（目前 P5 採清空重建）；Work 層級在 Output 來源下可否可靠建立；Harness／MEF 支援版本矩陣與失效降級策略。這些決策不應由重構本身默默改變現有 UX。

## 19. 參考文件

- [現行功能規格與狀態規則](../CopilotStatusNotifier/CopilotStatusNotifier.md)
- [開發文件與現行程式分層](DEVELOPMENT_TW.md)
- [Copilot Brokered Service 與 Hook API 調查](archive/copilot-status-api.md)
- [Copilot SDK 1.0.26 Output Inventory](copilot-sdk-v1.0.26-output-inventory.md)
- [設定選項規劃](options.md)
- [待辦與實機驗收記錄](../TODO.md)

## 附錄 A：高階類別圖

下圖只保留主要類別、介面與組裝關係；完整方法、事件與設定細節見[附錄 B](#附錄-b詳細類別圖參考)。

```mermaid
classDiagram
	direction LR

	class CopilotStatusNotifierPackage
	class CopilotStatusNotifierController
	class CopilotPrimarySourceHost
	class CopilotSourceCoordinator
	class ICopilotSourceAdapter {
		<<interface>>
	}
	class CopilotOutputSourceAdapter
	class CopilotHarnessShadowAdapter
	class CopilotOutputMonitor
	class CopilotEventParser
	class CopilotHarnessMefObservationSource
	class ICopilotStateCore {
		<<interface>>
	}
	class CopilotStateCoreAdapter
	class CopilotStateMachine
	class CopilotNotificationCoordinator
	class CopilotNotificationPolicy
	class ICopilotNotificationDispatcher {
		<<interface>>
	}
	class CopilotNotificationDispatcher
	class TaskbarOverlayController
	class TaskbarAttentionController
	class CopilotToastNotificationController
	class ToastHelperProcess {
		<<external>>
	}

	CopilotStatusNotifierPackage --> CopilotStatusNotifierController : 建立與擁有
	CopilotStatusNotifierController --> CopilotPrimarySourceHost : 驅動與切換
	CopilotStatusNotifierController --> CopilotNotificationCoordinator : 分派
	CopilotPrimarySourceHost --> CopilotSourceCoordinator : Output / Harness
	CopilotSourceCoordinator --> ICopilotSourceAdapter : 控制生命週期
	CopilotSourceCoordinator --> ICopilotStateCore : 持有與操作
	CopilotOutputSourceAdapter ..|> ICopilotSourceAdapter
	CopilotHarnessShadowAdapter ..|> ICopilotSourceAdapter
	CopilotOutputSourceAdapter --> CopilotOutputMonitor : 封裝
	CopilotOutputMonitor --> CopilotEventParser : 解析每一行
	CopilotHarnessShadowAdapter --> CopilotHarnessMefObservationSource : 唯讀觀察
	CopilotStateCoreAdapter ..|> ICopilotStateCore
	CopilotStateCoreAdapter --> CopilotStateMachine : 包裝既有 reducer
	CopilotNotificationCoordinator --> CopilotNotificationPolicy : 建立通知計畫
	CopilotNotificationCoordinator --> ICopilotNotificationDispatcher : 執行通知
	CopilotNotificationDispatcher ..|> ICopilotNotificationDispatcher
	CopilotNotificationDispatcher --> TaskbarOverlayController
	CopilotNotificationDispatcher --> TaskbarAttentionController
	CopilotNotificationDispatcher --> CopilotToastNotificationController
	CopilotToastNotificationController --> ToastHelperProcess : 啟動與清理
```

## 附錄 B：詳細類別圖（參考）

以下保留主要類別、方法與事件關係，供實作查閱。P5 的 Primary Host、Harness 來源與設定 store 已納入；為避免圖面過度膨脹，部分純資料欄位與 private helper 未逐一列出。

```mermaid
classDiagram
	direction LR

	class CopilotStatusNotifierPackage {
		+InitializeAsync()
		+Dispose()
	}
	class CopilotStatusNotifierController {
		+StartAsync()
		+Dispose()
		-OnTimerTick()
		-OnSourceTransitionReceived()
		-OnSourceStatusChanged()
		-OnPrimarySourceSettingChanged()
		-ApplyPrimarySourceAsync()
		-PublishTransition()
	}
	class CopilotStatusNotifierLog {
		+EventObserved()
		+ActivityChanged()
		+Diagnostic()
		+Error()
	}
	class CopilotNotificationSettingsStore {
		+Current
		+Changed
		+Update()
	}
	class CopilotPrimarySourceSettingsStore {
		+Current
		+Changed
		+Update()
	}
	class CopilotDebugSettingsStore {
		+Current
		+Changed
		+Update()
	}
	class VisualStudioWindowProvider {
		+GetHandle()
	}

	class CopilotPrimarySourceHost {
		+TransitionReceived
		+StatusChanged
		+ActiveSourceChanged
		+ActiveSource
		+Generation
		+IsRebuildPending
		+SetHarnessCoordinator()
		+Start()
		+Poll()
		+Tick()
		+GetSnapshot()
		+AcknowledgeTerminal()
		+CompleteRebuild()
		+SwitchTo()
		+Stop()
		+Dispose()
	}
	class CopilotSourceCoordinator {
		+TransitionReceived
		+StatusChanged
		+Generation
		+IsRunning
		+Health
		+Start()
		+Poll()
		+Tick()
		+GetSnapshot()
		+AcknowledgeTerminal()
		+Stop()
		+Dispose()
	}
	class ICopilotSourceAdapter {
		<<interface>>
		+EventsReceived
		+StatusChanged
		+Health
		+Start()
		+Poll()
		+ProcessStatus()
		+Stop()
	}
	class CopilotOutputSourceAdapter {
		+EventsReceived
		+StatusChanged
		+Health
		+Start()
		+Poll()
		+ProcessStatus()
		+Stop()
		+Dispose()
	}
	class CopilotHarnessShadowAdapter {
		+EventsReceived
		+StatusChanged
		+Health
		+Start()
		+Poll()
		+ProcessStatus()
		+Stop()
		+Dispose()
	}
	class CopilotOutputMonitor {
		+EventsReceived
		+SourceAvailable
		+SourceReset
		+SourceUnavailable
		+IsAttached
		+Poll()
		+Reset()
	}
	class CopilotEventParser {
		+ParseLine()
	}
	class CopilotHarnessMefObservationSource {
		+Sessions
		+ChatEvents
		+Start()
		+Dispose()
	}
	class CopilotHarnessEventMapper {
		+Map()
		+Reset()
	}
	class CopilotSourceHealthTracker {
		+Health
		+ResetCount
		+LastObservedAt
		+MarkAvailable()
		+MarkReset()
		+MarkUnavailable()
		+Reset()
	}

	class ICopilotStateCore {
		<<interface>>
		+Phase
		+BeginPoll()
		+Process()
		+Tick()
		+GetSnapshot()
		+AcknowledgeTerminal()
		+Reset()
	}
	class CopilotStateCoreAdapter {
		+BeginPoll()
		+Process()
		+Tick()
		+GetSnapshot()
		+AcknowledgeTerminal()
		+Reset()
		+Dispose()
	}
	class CopilotStateCoreEventAdapter {
		+FromCopilotEvent()
		+ToCopilotEvent()
	}
	class CopilotStateMachine {
		+Phase
		+BeginPoll()
		+Process()
		+Tick()
		+GetSnapshot()
		+AcknowledgeTerminal()
		+Reset()
	}
	class CopilotAttributionResolver {
		+RootContextSession
		+SetRootContext()
		+Resolve()
		+Reset()
	}
	class CopilotEventIndex {
		+RegisterEvent()
		+TryResolveParentChain()
		+RegisterToolCall()
		+RegisterRequest()
		+Clear()
	}
	class CopilotEventPhaseTracker {
		+Phase
		+IsReplaying
		+StartReplay()
		+EndReplay()
		+ConsumePersistedReplayEvent()
		+Reset()
	}
	class CopilotHistoryImporter {
		+TotalImported
		+Import()
		+GetImportedCount()
		+ResetSession()
		+Reset()
	}

	class CopilotNotificationCoordinator {
		+DispatchFailed
		+IsToastAvailable
		+DispatchSnapshot()
		+DispatchTerminal()
		+ApplySettings()
		+Reset()
		+Dispose()
	}
	class CopilotNotificationPolicy {
		+CreatePlan()
		+EvaluateTerminal()
		+ApplySettings()
		+Reset()
	}
	class CopilotNotificationSettings {
		+Default
		+TryCreate()
		+TryMigrateTables()
		+IsOverlayEnabled()
		+IsFlashEnabled()
		+IsToastEnabled()
	}
	class CopilotNotificationStateDefinitions {
		+All
		+DefaultRows()
		+UsesContinuousFlash()
	}
	class CopilotToastCoordinator {
		+Evaluate()
		+ApplySettings()
		+Reset()
	}
	class ICopilotNotificationDispatcher {
		<<interface>>
		+IsToastAvailable
		+SetOverlay()
		+SetFlash()
		+ShowToast()
		+Reset()
	}
	class CopilotNotificationDispatcher {
		+IsToastAvailable
		+SetOverlay()
		+SetFlash()
		+ShowToast()
		+Reset()
		+Dispose()
	}

	class TaskbarOverlayController {
		+SetActivity()
		+Dispose()
	}
	class OverlayIconFactory {
		+GetIcon()
		+Dispose()
	}
	class TaskbarAttentionController {
		+SetActivity()
		+Reset()
		+Dispose()
	}
	class TaskbarAttentionPolicy {
		+Update()
		+Reset()
	}
	class CopilotToastNotificationController {
		+Notify()
		+RepairRegistration()
		+Dispose()
	}
	class ToastHelperProcess {
		<<external>>
	}
	class DTE2 {
		<<external>>
	}
	class DispatcherTimer {
		<<external>>
	}

	CopilotStatusNotifierPackage --> CopilotStatusNotifierController : 建立與擁有
	CopilotStatusNotifierController --> CopilotPrimarySourceHost : 組裝與驅動
	CopilotStatusNotifierController --> CopilotNotificationCoordinator : 組裝與使用
	CopilotStatusNotifierController --> CopilotNotificationSettingsStore : 讀取與訂閱
	CopilotStatusNotifierController --> CopilotPrimarySourceSettingsStore : 讀取與訂閱
	CopilotStatusNotifierController --> CopilotDebugSettingsStore : 讀取與訂閱
	CopilotStatusNotifierController --> CopilotStatusNotifierLog : 寫入診斷
	CopilotStatusNotifierController --> VisualStudioWindowProvider : 解析 HWND
	CopilotStatusNotifierController --> DispatcherTimer : 每 250 ms 驅動
	CopilotStatusNotifierController --> DTE2 : 讀取標題與前景資訊

	CopilotPrimarySourceHost --> CopilotSourceCoordinator : Output / Harness
	CopilotSourceCoordinator --> ICopilotSourceAdapter : 控制生命週期
	CopilotSourceCoordinator --> ICopilotStateCore : 持有與操作
	CopilotOutputSourceAdapter ..|> ICopilotSourceAdapter
	CopilotHarnessShadowAdapter ..|> ICopilotSourceAdapter
	CopilotOutputSourceAdapter --> CopilotOutputMonitor : 封裝
	CopilotOutputSourceAdapter --> CopilotSourceHealthTracker : 追蹤健康
	CopilotHarnessShadowAdapter --> CopilotHarnessMefObservationSource : 唯讀觀察
	CopilotHarnessShadowAdapter --> CopilotHarnessEventMapper : 映射標準事件
	CopilotHarnessShadowAdapter --> CopilotSourceHealthTracker : 追蹤健康
	CopilotOutputMonitor --> CopilotEventParser : 解析每一行
	CopilotOutputMonitor --> DTE2 : 讀取 Output pane

	CopilotStateCoreAdapter ..|> ICopilotStateCore
	CopilotStateCoreAdapter --> CopilotStateMachine : 包裝既有 reducer
	CopilotSourceCoordinator ..> CopilotStateCoreEventAdapter : 正規化事件
	CopilotStateCoreAdapter ..> CopilotStateCoreEventAdapter : 轉換輸入
	CopilotStateMachine --> CopilotAttributionResolver : 解析 session 歸屬
	CopilotStateMachine --> CopilotEventPhaseTracker : 區分 Live 與 Replay
	CopilotStateMachine --> CopilotHistoryImporter : 統計 replay 匯入
	CopilotStateMachine --> CopilotEventIndex : replay work index
	CopilotAttributionResolver --> CopilotEventIndex : 建立事件關係索引

	CopilotNotificationCoordinator --> CopilotNotificationPolicy : 建立通知計畫
	CopilotNotificationCoordinator --> ICopilotNotificationDispatcher : 執行通知
	CopilotNotificationPolicy --> CopilotToastCoordinator : Toast 去重
	CopilotNotificationPolicy ..> CopilotNotificationSettings : 讀取通道設定
	CopilotNotificationSettings ..> CopilotNotificationStateDefinitions : 驗證狀態與預設值
	CopilotNotificationSettingsStore ..> CopilotNotificationSettings : 發布目前設定

	CopilotNotificationDispatcher ..|> ICopilotNotificationDispatcher
	CopilotNotificationDispatcher --> TaskbarOverlayController
	CopilotNotificationDispatcher --> TaskbarAttentionController
	CopilotNotificationDispatcher --> CopilotToastNotificationController
	TaskbarOverlayController --> OverlayIconFactory : 建立與快取圖示
	TaskbarAttentionController --> TaskbarAttentionPolicy : 決定閃爍請求
	CopilotToastNotificationController --> ToastHelperProcess : 啟動與清理
```

## 附錄 C：建議程式目錄（概念）

以下是邏輯分組提案；依目前專案逐檔明列 `Compile` 項目的慣例，新增檔案時需同步更新 `.csproj`。不代表必須一次建立所有檔案或 namespace，也不要求為了符合目錄表而大幅重新命名現有類別。

```text
CopilotStatusNotifier/
  Host/                 VSIX lifecycle, composition, settings, foreground context
  Sources/
	Abstractions/       IStatusSource, normalized updates, capabilities, health
	Output/             Output reader, parser, attribution, Output adapter
	Harness/            Harness/MEF backend adapter (P4 Shadow / P5 opt-in Primary)
	BrokeredService/    僅 API-created sessions 另案評估
	Hooks/              僅 API-created sessions 另案評估
	Coordination/       Primary/Shadow, generation, sync and failover policy
  State/                session/work store, reducer, transitions, clock rules
  Projections/          aggregate, work transition, diagnostic projections
  Notifications/
	Policy/             notification plans and foreground/background policy
	Dispatch/           Overlay, Flash, Toast dispatchers
  Diagnostics/          privacy-safe diagnostics and replay support
```

新來源未驗證前，不建立空殼實作或宣稱已支援。