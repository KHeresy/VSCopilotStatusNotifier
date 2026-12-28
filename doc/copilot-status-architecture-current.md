# Copilot Status Notifier 目前架構

> 本文件描述目前 **0.4.0** 的實作，作為程式碼導覽與責任邊界說明；不是未來規劃。
>
> 原始重構目標、階段規劃與歷次修正紀錄請參閱
> [copilot-status-architecture-plan.md](copilot-status-architecture-plan.md)。
>
> **目前 GitHub Copilot Output 是唯一的 Primary 來源。**
> P4 已接入預設關閉的 Harness／MEF Shadow adapter；Shadow 只產生去識別差異診斷，不寫入正式 Store、不觸發 Overlay、Flash 或 Toast，也不影響 Primary。
>
> P4 程式與自動測試已完成，正式 Shadow 核心 Exp 的 TC-21～TC-23 已通過；TC-24～TC-26 與 P3 真實 DTE／Exp 驗收已於 2026-12-28 暫緩，未驗證項目不得視為通過。Brokered Service／Hook 對內建 Chat UI 不可行，詳見[先期測試結果](copilot-chat-monitoring-probe-results.md)。

## 1. 架構概觀

系統的主要資料流與分層如下。先以簡略架構圖呈現主要層級與資料流，完整元件關係見 1.1 詳細架構圖。

```mermaid
flowchart LR
	Output["Visual Studio Output<br/>GitHub Copilot pane"]
	Monitoring["Monitoring<br/>Output 讀取與事件解析"]
	State["State Core<br/>Session 與活動狀態"]
	Host["Hosting<br/>Controller 與生命週期"]
	Notifications["Notifications<br/>政策與分派"]
	Windows["Windows 通知通道<br/>Overlay / Flash / Toast Helper"]

	Output --> Monitoring
	Monitoring --> State
	State --> Host
	Host --> Notifications
	Notifications --> Windows
	Host -.-> Monitoring
	Host -.-> State
```

### 1.1 詳細架構圖

以下保留各層主要元件、子系統與資料流。

```mermaid
flowchart LR
	subgraph "Visual Studio / Hosting"
		DTE["DTE2<br/>GitHub Copilot Output pane"]
		Host["CopilotStatusNotifierPackage<br/>CopilotStatusNotifierController"]
		Stores["CopilotNotificationSettingsStore<br/>CopilotDebugSettingsStore<br/>CopilotStatusNotifierLog"]
	end

	subgraph "Monitoring / Source"
		Monitor["CopilotOutputMonitor"]
		Parser["CopilotEventParser"]
		Adapter["CopilotOutputSourceAdapter"]
		Coordinator["CopilotSourceCoordinator"]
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
	Monitor -->|"events / status"| Adapter
	Adapter --> Coordinator
	Coordinator --> Core
	Core --> Machine
	Machine --> Attribution
	Machine --> Phase
	Core -->|"snapshot / Diagnostic / TerminalReached"| Coordinator
	Coordinator -->|"TransitionReceived / status"| Host
	Host -->|"Poll / Tick / AcknowledgeTerminal"| Coordinator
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

### 分層與責任

| 層級 | 主要責任 | 不負責的事 |
| --- | --- | --- |
| Hosting | Visual Studio 服務、套件生命週期、設定、前景判斷、時鐘與物件組裝 | Output 格式解析、session reducer、原生通知 API 細節 |
| Monitoring | Output 連接、增量讀取、文字解析、來源健康、generation 與來源路由 | 活動狀態的最終判定、通知政策 |
| State | 標準事件、session 歸屬、狀態轉移、時間規則、replay 與 snapshot | DTE、Windows API、Toast 程序 |
| Notifications | 通知政策、去重、通知順序、終態通知與通道錯誤隔離 | Output 讀取、session 歸屬 |
| Shell | Windows 工作列、Visual Studio HWND 與原生 API 互操作 | Copilot 事件語意 |
| Toast Helper | 獨立程序中的 Windows App SDK 通知、註冊與通知啟動 | Visual Studio 內的狀態推斷 |

## 2. 高階類別圖

下圖只保留主要類別、介面與組裝關係，先呈現大架構；完整方法、事件與設定細節見 2.1 詳細類別圖。

```mermaid
classDiagram
	direction LR

	class CopilotStatusNotifierPackage
	class CopilotStatusNotifierController
	class CopilotSourceCoordinator
	class ICopilotSourceAdapter {
		<<interface>>
	}
	class CopilotOutputSourceAdapter
	class CopilotOutputMonitor
	class CopilotEventParser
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
	CopilotStatusNotifierController --> CopilotSourceCoordinator : 驅動
	CopilotStatusNotifierController --> CopilotNotificationCoordinator : 分派
	CopilotSourceCoordinator --> ICopilotSourceAdapter : 控制生命週期
	CopilotSourceCoordinator --> ICopilotStateCore : 持有與操作
	CopilotOutputSourceAdapter ..|> ICopilotSourceAdapter
	CopilotOutputSourceAdapter --> CopilotOutputMonitor : 封裝
	CopilotOutputMonitor --> CopilotEventParser : 解析每一行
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

### 2.1 詳細類別圖（參考）

以下保留完整類別、方法與事件關係，供實作查閱。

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
	class CopilotDebugSettingsStore {
		+Current
		+Changed
		+Update()
	}
	class VisualStudioWindowProvider {
		+GetHandle()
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
	CopilotStatusNotifierController --> CopilotSourceCoordinator : 組裝與驅動
	CopilotStatusNotifierController --> CopilotNotificationCoordinator : 組裝與使用
	CopilotStatusNotifierController --> CopilotNotificationSettingsStore : 讀取與訂閱
	CopilotStatusNotifierController --> CopilotDebugSettingsStore : 讀取與訂閱
	CopilotStatusNotifierController --> CopilotStatusNotifierLog : 寫入診斷
	CopilotStatusNotifierController --> VisualStudioWindowProvider : 解析 HWND
	CopilotStatusNotifierController --> DispatcherTimer : 每 250 ms 驅動
	CopilotStatusNotifierController --> DTE2 : 讀取標題與前景資訊

	CopilotSourceCoordinator --> ICopilotSourceAdapter : 控制生命週期
	CopilotSourceCoordinator --> ICopilotStateCore : 持有與操作
	CopilotOutputSourceAdapter ..|> ICopilotSourceAdapter
	CopilotOutputSourceAdapter --> CopilotOutputMonitor : 封裝
	CopilotOutputSourceAdapter --> CopilotSourceHealthTracker : 追蹤健康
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

## 3. 執行流程

### 3.1 套件啟動與卸載

1. `CopilotStatusNotifierPackage` 在無方案或有方案時背景自動載入，切換至 Visual Studio 主執行緒並取得 `DTE2`。
2. Package 建立 `CopilotStatusNotifierController`。Controller 建構 State Core、Output Monitor、Source Adapter、Source Coordinator 與 250 ms `DispatcherTimer`。
3. `StartAsync` 取得 shell、建立 HWND provider 與三種通知通道，讀取及訂閱設定，然後啟動來源與 Timer。
4. 套件卸載時，Controller 停止 Timer、取消事件與設定訂閱，釋放 Source Coordinator、State Core、通知通道及 Toast 註冊資源。

### 3.2 每 250 ms 的主要流程

```mermaid
sequenceDiagram
	autonumber
	participant Timer as DispatcherTimer
	participant Host as Controller
	participant Source as SourceCoordinator
	participant Adapter as OutputSourceAdapter
	participant Monitor as OutputMonitor
	participant Parser as EventParser
	participant Core as StateCoreAdapter
	participant Reducer as StateMachine
	participant Notify as NotificationCoordinator
	participant Dispatch as NotificationDispatcher
	participant Shell as Shell and Toast Helper

	Timer->>Host: Tick
	Host->>Source: Poll(foregroundForCompletion)
	Source->>Core: BeginPoll()
	Source->>Adapter: Poll(foregroundForCompletion)
	Adapter->>Monitor: Poll()
	Monitor->>Monitor: 附加 pane、檢查錨點、增量讀取
	Monitor->>Parser: ParseLine(line, timestamp)
	Parser-->>Monitor: CopilotEvent
	Monitor-->>Adapter: EventsReceived 或來源狀態
	Adapter-->>Source: generation + events/status

	loop 每個目前 generation 的 Primary 事件
		Source->>Core: Process(normalized event)
		Core->>Reducer: Process(CopilotEvent, isForeground)
		Reducer-->>Core: Diagnostic 或 TerminalReached
		Core-->>Source: snapshot + ordered outputs
		Source-->>Host: TransitionReceived
		Host->>Host: PublishTransition()

		opt TerminalReached
			Host->>Notify: DispatchTerminal()
			Notify->>Dispatch: ShowToast()
			Dispatch->>Shell: 啟動 Toast Helper
		end
	end

	Host->>Source: Tick(now, foregroundForCompletion)
	Source->>Core: Tick(input)
	Core->>Reducer: Tick(now, isForeground)
	Reducer-->>Core: outputs and snapshot
	Core-->>Source: CopilotStateCoreTransition
	Source-->>Host: 回傳 Tick transition
	Host->>Host: PublishTransition()

	opt 目前為前景且有未確認終態
		Host->>Source: AcknowledgeTerminal(now, 1 second)
		Source->>Core: AcknowledgeTerminal()
		Host->>Source: GetSnapshot(now)
		Source-->>Host: 更新後 snapshot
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

### 3.3 來源狀態流程

| 來源狀態 | Coordinator 處理 | Controller 處理 |
| --- | --- | --- |
| `Available` | 更新來源健康資訊並發布狀態 | 記錄 Output 已附加；從目前尾端監控新輸出 |
| `Reset` | 重設 State Core，清除 session projection 與歸屬資料 | 重設通知政策與平台通知狀態，記錄重新同步 |
| `Unavailable` | 重設 State Core，清除 session projection 與歸屬資料 | 重設通知政策與平台通知狀態，記錄來源不可用 |

來源不可用不代表 Copilot 工作成功、失敗、取消或正在等待；系統不會因來源失效而偽造終態事件。

## 4. Hosting／Composition 模組

Hosting 是 Visual Studio 與核心邏輯之間的組裝層。

| 檔案 | 功能與責任 |
| --- | --- |
| [Hosting/CopilotStatusNotifierPackage.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierPackage.cs) | `AsyncPackage` 進入點。背景自動載入、取得 `DTE2`、建立並啟動 Controller；套件卸載時釋放 Controller。 |
| [Hosting/CopilotStatusNotifierController.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierController.cs) | 組裝 State Core、Output Monitor、Source Adapter、Source Coordinator、通知元件與 Timer。負責設定訂閱、前景判斷、來源事件接收、終態處理、通知分派與卸載。 |
| [Hosting/CopilotObjectArraySettingsPrototype.cs](../CopilotStatusNotifier/Hosting/CopilotObjectArraySettingsPrototype.cs) | 定義 Visual Studio Extensibility 設定 contribution、前景／背景通知 ObjectArray、Debug Information 設定、設定項目轉換器，以及 `CopilotNotificationSettingsStore`／`CopilotDebugSettingsStore`。 |
| [Hosting/CopilotStatusNotifierLog.cs](../CopilotStatusNotifier/Hosting/CopilotStatusNotifierLog.cs) | 將來源、事件、狀態、通知決策、設定與平台錯誤寫入 `Copilot Status Notifier` Output pane 與 ActivityLog；Debug Information 控制詳細診斷。 |

Hosting 不負責 Output 行的具體解析規則、session 狀態轉移，或 Overlay、Flash、Toast 的個別平台 API 細節。

## 5. Monitoring／Source 模組

Monitoring 將不穩定的 Output 格式隔離在來源邊界內，對外提供標準事件與來源狀態。

| 檔案 | 功能與責任 |
| --- | --- |
| [Monitoring/CopilotSourceContracts.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceContracts.cs) | 定義 `Primary`／`Shadow` 角色、`Available`／`Reset`／`Unavailable` 狀態、帶 generation 的事件參數，以及 `ICopilotSourceAdapter`。 |
| [Monitoring/CopilotOutputMonitor.cs](../CopilotStatusNotifier/Monitoring/CopilotOutputMonitor.cs) | 附加 `GitHub Copilot` Output pane，從目前尾端開始增量讀取，處理換行、過長行、重連、截斷與快速清空／寫回，並發布事件及來源狀態。 |
| [Monitoring/CopilotEventParser.cs](../CopilotStatusNotifier/Monitoring/CopilotEventParser.cs) | 以 regex 將 Output 行轉換為 `CopilotEvent`，解析 session、send、tool、permission、plan、error、idle、restore、replay 與 envelope metadata；`(type=...)` 只取事件 header，payload 內文字不可偽造事件型別，`debugger_wait` 的 `waitMode` 只讀 args JSON top-level 欄位。 |
| [Monitoring/CopilotOutputSourceAdapter.cs](../CopilotStatusNotifier/Monitoring/CopilotOutputSourceAdapter.cs) | 封裝 `CopilotOutputMonitor`，附加 generation、維護來源健康、轉發事件與狀態，並在每位訂閱者呼叫前檢查生命週期與 generation。 |
| [Monitoring/CopilotSourceCoordinator.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceCoordinator.cs) | 統一持有並操作 `ICopilotStateCore`。負責來源啟停、Poll、BeginPoll、Process、Tick、snapshot、終態確認、reset、Primary／Shadow 路由與 generation 隔離。 |
| [Monitoring/CopilotSourceHealth.cs](../CopilotStatusNotifier/Monitoring/CopilotSourceHealth.cs) | 追蹤 `Unknown`／`Healthy`／`Unavailable` 健康狀態、reset 次數與最後觀察時間。它與 Copilot 活動狀態是不同的概念。 |
| [Monitoring/CopilotHistoryImporter.cs](../CopilotStatusNotifier/Monitoring/CopilotHistoryImporter.cs) | 統計 replay 匯入總數與各 session 匯入數量，不保存原始對話或 Output 內容。 |
| [Monitoring/Harness/CopilotHarnessObservation.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessObservation.cs) | 定義去識別 Harness 觀察契約與來源抽象；不包含 prompt、回答、工具參數或 inline answer。 |
| [Monitoring/Harness/CopilotHarnessEventMapper.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessEventMapper.cs) | 將回應、工具、權限、inline request 與 session 生命週期映射為標準事件，處理 `ask_question` 關聯、synthetic input wait、session 替換與終態清理。 |
| [Monitoring/Harness/CopilotHarnessShadowAdapter.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessShadowAdapter.cs) | 將觀察來源包成 Shadow adapter，提供 generation 隔離、健康狀態、逐訂閱者例外隔離與成對資源釋放。 |
| [Monitoring/Harness/CopilotHarnessShadowFeature.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessShadowFeature.cs) | 讀取 `COPILOT_STATUS_NOTIFIER_HARNESS_SHADOW`；僅 `1`、`true`、`yes`、`on`（不分大小寫）啟用，預設關閉。 |
| [Monitoring/Harness/CopilotHarnessMefObservationSource.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotHarnessMefObservationSource.cs) | 唯讀探索 `ICopilotBackend`／`ISessionSource`，處理同 key session 替換、歷史 replay、null progress、inline request `State` 與逐來源 `SessionsReady` 聚合／恢復；非 transcript session 等待歷史就緒後才訂閱，並過濾 replayed tool 與非 `Pending` 初始 confirmation／user-input。 |
| [Monitoring/Harness/HarnessHistoryReadinessGate.cs](../CopilotStatusNotifier/Monitoring/Harness/HarnessHistoryReadinessGate.cs) | 以 `IBackendSessionHistoryReadiness.EnsureHistoryReadyAsync` 建立 replay／live 邊界；僅重試可恢復的 `InvalidOperationException`，就緒 callback 例外不重試，Dispose 時取消等待。 |
| [Monitoring/Harness/HarnessObservationPolicy.cs](../CopilotStatusNotifier/Monitoring/Harness/HarnessObservationPolicy.cs) | 定義 replayed tool 過濾與 confirmation／user-input 初始狀態僅接受 `Pending` 的可測試政策。 |
| [Monitoring/Harness/CopilotShadowDiagnostics.cs](../CopilotStatusNotifier/Monitoring/Harness/CopilotShadowDiagnostics.cs) | 以獨立 Shadow State Core 產生去識別差異診斷；session ID 僅保留截斷雜湊，且診斷例外不外溢。 |

Harness／MEF Shadow 僅在 feature flag 啟用時由 Controller 組裝；MEF callback 經 UI thread dispatch，Shadow 失敗不影響 Primary。

### Output 來源的重要限制與同步規則

- 重新附加時從目前 Output 尾端開始，不重放離線 backlog。
- 每次最多讀取 128 KiB；單行超過 4096 字元時，丟棄至下一個換行。
- DTE absolute offset 是 **1-based**。
- DTE 將 CRLF 等 newline sequence 視為一個 offset 位置，但 .NET 字串中的 `\r\n` 是兩個 UTF-16 code units，因此不能用 `string.Length` 反推 DTE offset。
- 讀取錨點保存 DTE 起始／結束 offset，以及最多 256 個 DTE offset 位置範圍的 64-bit FNV-1a 雜湊；不保存原始 Output。
- 若 end offset 縮小或錨點雜湊不符，該次 Poll 只重設 reader 並發布 `SourceReset`，下一次 Poll 才讀取新內容。
- 錨點不是完整文件版本機制；若替換後相關範圍內容完全相同，仍可能無法辨識替換。
- 來源回呼位於 Output I/O 例外邊界之外，訂閱者例外不會被誤判為來源不可用。

### Generation 與例外邊界

- Adapter 與 Coordinator 都在事件、狀態及 transition 的每位訂閱者呼叫前重新檢查目前 generation。
- 訂閱者例外會逐人隔離；某位訂閱者 Stop、Start 或 Dispose 後，舊世代資料不會繼續發給後續訂閱者。
- Coordinator 對每個事件處理前也檢查 generation；`Shadow` 事件不進入正式 State Core。
- Output Poll 的 I/O 例外邊界處理 `COMException`、`InvalidCastException`、`ArgumentException`；事件與狀態發布則在邊界外逐訂閱者隔離例外。
- Harness／MEF 的 Sessions／ChatEvents callback 可能來自背景執行緒；Controller 透過 `DispatchShadow` 排入 UI thread，dispatch、診斷、比較與終態確認例外均被隔離。

## 6. State／State Core 模組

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

### 狀態與投影規則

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

### 權限等待確認與安靜期

**問題**：allow-all 模式下，同一批自動核准的權限請求可能因 Visual Studio Output 視窗的寫入延遲而跨 poll 抵達。2026-12-23 的 `c.log`／`cn.log` 中，3 個 `kind=read` 請求與前 2 個 completion 在同一個 poll 被讀到，最後 1 個 completion 延到下一個 poll；舊規則只看「入庫滿 4 polls 且滿 1 秒」，因此在最後一個 completion 抵達前誤送出 `WaitingForPermission` 通知。

**決策**：權限或計畫等待除了原有的 4 polls 與 1 秒門檻，還必須所屬 session 的 `LastActivity` 已安靜至少 1 秒。任何可歸屬且被接受的新事件都會刷新 `LastActivity`，所以同一批輸出仍在寫入時不會進入等待；真正等待使用者授權時不會再有同 session 事件，安靜期與原門檻同時到期，不增加通知延遲。安靜期以 session 為範圍，其他 session 的輸出不會延後通知。等待一旦確認，會 latch 到該請求完成，避免後續活動讓 Overlay／Toast 狀態閃爍。

**未採用方案**：

- 依賴日誌行的 `HH:mm:ss:fff` 時間戳判斷 completion 先後：Visual Studio 預設 Output 不一定啟用時間戳。
- 單純拉長 grace period 或增加 confirmation polls：會同步延後真正需要授權時的通知。

**限制**：若整批 completion 都延遲超過安靜期，仍無法與真正等待區分；此機制處理的是已觀察到的「同批輸出尚未寫完」情況。

### 歸屬與 Replay

- 事件可透過明確 session、event index、parent chain、root owner、tool call、request 或唯一 active session 歸屬。
- 無法安全歸屬的事件會進入 quarantine，不會任意套用到其他 session。
- 事件索引最多保留 100000 個事件；replay 使用獨立 work index，避免污染 live mapping。
- Replay 會統計匯入數量並還原必要的狀態上下文，但不補送 live 通知。
- Reset／Unavailable 清除 projection 與通知狀態，不偽造 `Succeeded`、`Cancelled`、`Failed` 或已知 `Idle`。

## 7. Notifications 模組

Notifications 將「目前狀態是什麼」與「如何通知使用者」分開。

| 檔案 | 功能與責任 |
| --- | --- |
| [Notifications/CopilotNotificationCoordinator.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationCoordinator.cs) | 根據政策建立通知計畫並呼叫 Dispatcher；同檔案定義 `CopilotNotificationPlan`、`ICopilotNotificationDispatcher` 與通知錯誤事件。 |
| [Notifications/CopilotNotificationPolicy.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationPolicy.cs) | 依活動狀態、前景／背景與設定決定 Overlay、Flash、Toast；同檔案也定義 `CopilotNotificationSettings`、設定列與表格遷移邏輯。 |
| [Notifications/CopilotNotificationStateDefinitions.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationStateDefinitions.cs) | 集中定義狀態 key、顯示資源、預設通道、schema 版本與持續閃爍規則；目前支援 schema 1／2。 |
| [Notifications/CopilotToastCoordinator.cs](../CopilotStatusNotifier/Notifications/CopilotToastCoordinator.cs) | 對非終態活動做 Toast 去重，並將終態標記為由逐 session terminal event 處理。 |
| [Notifications/CopilotNotificationDispatcher.cs](../CopilotStatusNotifier/Notifications/CopilotNotificationDispatcher.cs) | 將通知計畫轉成 Overlay、Flash、Toast 平台操作，並負責通道 reset 與釋放。 |
| [Notifications/CopilotToastNotificationController.cs](../CopilotStatusNotifier/Notifications/CopilotToastNotificationController.cs) | 啟動獨立 Toast Helper，傳遞活動狀態、Visual Studio 路徑／PID／HWND 與延遲取得的視窗標題；處理註冊修復、helper 結束與卸載清理。 |

### 通知政策與順序

- `DispatchSnapshot` 保持 **Overlay → Flash → Toast** 順序。
- 各通道獨立捕捉例外；其中一個通道失敗不會抑制其他通道。
- Overlay 設定關閉時以 `Idle` 清除圖示；Flash 由設定與狀態政策決定。
- 非終態 Toast 依活動狀態去重；終態 Toast 由每個 session 的 `TerminalReached` 事件處理，避免一個 session 的失敗／取消遮蔽另一個 session 的成功。
- Toast 標題採延遲取得，DTE title lookup 位於 Toast 失敗邊界內。
- 設定使用穩定英文 state key，顯示名稱由字串資源本地化；前景與背景各有獨立通知表。

## 8. Shell／Windows 互操作模組

| 檔案 | 功能與責任 |
| --- | --- |
| [Shell/TaskbarOverlayController.cs](../CopilotStatusNotifier/Shell/TaskbarOverlayController.cs) | 透過 `ITaskbarList3.SetOverlayIcon` 設定或清除 Visual Studio 工作列狀態圖示，並處理 COM 重試與釋放。 |
| [Shell/OverlayIconFactory.cs](../CopilotStatusNotifier/Shell/OverlayIconFactory.cs) | 產生並快取各狀態 16×16 icon；`Idle` 回傳空圖示，卸載時釋放原生 icon。 |
| [Shell/TaskbarAttentionController.cs](../CopilotStatusNotifier/Shell/TaskbarAttentionController.cs) | 透過 `FlashWindowEx` 套用、停止或重設工作列閃爍。 |
| [Shell/TaskbarAttentionPolicy.cs](../CopilotStatusNotifier/Shell/TaskbarAttentionPolicy.cs) | 將狀態與設定轉成閃爍請求；有限閃爍為 3 次，等待類狀態可持續閃爍直到前景。 |
| [Shell/VisualStudioWindowProvider.cs](../CopilotStatusNotifier/Shell/VisualStudioWindowProvider.cs) | 從目前 process 與 `IVsUIShell` 解析並快取可用的 Visual Studio 主視窗 HWND。 |
| [Shell/NativeMethods.cs](../CopilotStatusNotifier/Shell/NativeMethods.cs) | 封裝 user32、taskbar COM、`ITaskbarList3` 與 `FLASHWINFO` 等原生宣告。 |

`SetThumbnailTooltip` 已評估沒有明確視覺變化，標記為不適用；目前不是通知通道，也不應視為已實作功能。

## 9. Toast Helper 模組

Toast Helper 是主 VSIX 之外的獨立 .NET 8 Windows App SDK 程式，避免把 Windows App SDK 的通知生命週期直接耦合進 Visual Studio 套件。

| 檔案 | 功能與責任 |
| --- | --- |
| [CopilotStatusNotifierToastHelper/Program.cs](../CopilotStatusNotifierToastHelper/Program.cs) | 處理 `--notify`、`--repair`、`--unregister`，註冊 Windows App Notification、顯示狀態訊息與圖示，並在點擊通知後啟動或還原 Visual Studio。 |
| [CopilotStatusNotifierToastHelper/CopilotStatusNotifierToastHelper.csproj](../CopilotStatusNotifierToastHelper/CopilotStatusNotifierToastHelper.csproj) | 定義 `net8.0-windows10.0.19041.0`、win-x64、self-contained、Windows App SDK 與通知圖示資產。 |
| `CopilotStatusNotifierToastHelper/Assets/` | 提供各活動狀態的 Toast 圖示與應用程式圖示。 |
| [CopilotStatusNotifier/CopilotStatusNotifier.csproj](../CopilotStatusNotifier/CopilotStatusNotifier.csproj) | 主 VSIX 專案，目標框架為 `vs18_12`；`PublishToastHelper` target 以 win-x64、self-contained 發布 Helper 到 VSIX 的 `Notifications` 子目錄。 |

主程式透過 process 啟動 helper，而不是在 Visual Studio process 內直接顯示 Windows App SDK Toast。

## 10. 測試模組

測試專案為 [tests/CopilotStatusNotifier.Tests/CopilotStatusNotifier.Tests.csproj](../tests/CopilotStatusNotifier.Tests/CopilotStatusNotifier.Tests.csproj)，目標為 .NET Framework 4.8、MSTest 3.6.4，直接連結核心來源檔，並以 fake DTE／SDK stubs 測試邊界行為。目前完整 CLI 測試為 **284 passed、0 failed、0 skipped**；MEF source 因相依 Copilot／Harness 組件，核心 TC-21～TC-23 已另以 Exp 實機驗證，TC-24～TC-26 則暫緩。

| 檔案 | 主要涵蓋範圍 |
| --- | --- |
| [tests/CopilotStatusNotifier.Tests/CopilotEventParserTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotEventParserTests.cs) | Output 行解析、session／tool／permission／replay 等事件格式。 |
| [tests/CopilotStatusNotifier.Tests/CopilotStateMachineTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotStateMachineTests.cs) | 狀態轉移、等待、終態、時間規則與 reset。 |
| [tests/CopilotStatusNotifier.Tests/CopilotMultiSessionTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotMultiSessionTests.cs) | 多 session 歸屬、等待投影、終態優先序與通知隔離。 |
| [tests/CopilotStatusNotifier.Tests/CopilotStateCoreParityTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotStateCoreParityTests.cs) | State Core adapter 與既有 reducer 的行為 parity、輸出順序與終態事件。 |
| [tests/CopilotStatusNotifier.Tests/CopilotSourceCoordinatorTests.cs](../tests/CopilotStatusNotifier.Tests/CopilotSourceCoordinatorTests.cs) | 來源生命週期、generation、Primary／Shadow、狀態 reset、重入行為與資源釋放。 |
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

## 11. 主要資料契約

| 契約 | 所在位置 | 用途 |
| --- | --- | --- |
| `CopilotEvent` | `State/CopilotEvent.cs` | Output parser 與既有 reducer 使用的事件資料。 |
| `CopilotStateCoreEvent` | `State/CopilotStateCore.cs` | Source Coordinator 傳入 State Core 的標準輸入事件。 |
| `CopilotStateCoreTick` | `State/CopilotStateCore.cs` | 將目前時間與前景資訊傳入時間規則。 |
| `CopilotStateCoreTransition` | `State/CopilotStateCore.cs` | 封裝 snapshot 與有序 Diagnostic／TerminalReached outputs。 |
| `CopilotStatusNotifierSnapshot` | `State/CopilotStateMachine.cs` | 對外提供聚合活動、active session 數量、未確認終態與終態時間。 |
| `CopilotSourceEventsEventArgs` | `Monitoring/CopilotSourceContracts.cs` | 攜帶來源 generation 與一批 `CopilotEvent`。 |
| `CopilotSourceStatusEventArgs` | `Monitoring/CopilotSourceContracts.cs` | 攜帶來源 generation 與 Available／Reset／Unavailable 狀態。 |
| `CopilotNotificationPlan` | `Notifications/CopilotNotificationCoordinator.cs` | 封裝 Overlay 活動、Flash 開關與 Toast 決策。 |

State Core 的輸出順序由 `CopilotStateCoreAdapter` 保留，讓日誌與終態通知維持 reducer 原本觀察到的順序。

## 12. Threading 與例外邊界

### UI thread

以下操作目前要求在 Visual Studio UI thread 執行：

- DTE Output pane 與 TextDocument 存取。
- Source Adapter 與 Source Coordinator 的事件／狀態回呼。
- Controller 的 Timer、設定套用與通知處理。
- Taskbar Overlay、Flash 與 Toast Controller。
- Visual Studio HWND 解析與主視窗標題取得。

程式使用 `ThreadHelper.ThrowIfNotOnUIThread()` 防護；需要從背景工作回到 UI thread 時，使用 `JoinableTaskFactory`。

State Core 與 reducer 本身不依賴 DTE 或 Windows API，但目前由 Hosting 在 UI thread 上驅動，不代表已設計成可從任意背景執行緒並行呼叫。

### 例外隔離

- Output I/O 例外與訂閱者例外分開處理。
- Output 事件與狀態逐訂閱者隔離。
- Adapter 與 Coordinator 在每位訂閱者呼叫前重新檢查 generation。
- 單一事件處理失敗不應略過同批後續事件。
- 單一通知通道失敗不應阻止其他通知通道。
- 來源 Reset／Unavailable 不會轉換成虛構的終態。

## 13. 目前完成邊界

| 項目 | 狀態 |
| --- | --- |
| P0：通知契約、來源健康、可注入時鐘 | 已完成 |
| P1：通知政策、通知協調器、Dispatcher | 已完成 |
| P2：State Core 契約、adapter、parity 測試 | 已完成 |
| P3：Output Source Adapter、Source Coordinator、生命週期與 generation | 程式與自動測試已完成；真實 DTE／Exp 驗收於 2026-12-28 暫緩 |
| 多 session、等待狀態、終態通知與設定遷移 | 已完成 |
| Output 截斷、CRLF、快速清空／寫回與重入防護 | 已完成程式與自動測試修正；真實 DTE 行為未實機驗證 |
| P4：Harness／MEF Shadow adapter、去識別診斷與自動測試 | 程式與自動測試已完成（284 passed）；TC-21～TC-23 核心 Exp 通過，TC-24～TC-26 暫緩，TC-19 暫緩、TC-20 跳過 |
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

## 14. 驗證方式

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

本文件只描述目前實作；新增替代來源或改變來源、State Core、通知邊界時，應同步更新本文件與原始架構計畫。
