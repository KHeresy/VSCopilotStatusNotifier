# Copilot 狀態監測替代 API：Brokered Service 訂閱與 Hook

記錄 Visual Studio 18 內建 GitHub Copilot 提供的 Brokered Service 與 Hook 結構化 API 原始分析。2026-12-24 實測後，內建 Copilot Chat 的可行替代來源改為 MEF／Harness backend。正式擴充套件目前以 Output 為預設 Primary，並提供預設關閉的 Harness／MEF Shadow 與實驗性 Harness Primary；現行做法與狀態定義請參閱 [CopilotStatusNotifier.md](../../CopilotStatusNotifier/CopilotStatusNotifier.md)。

> 2026-12-24 已完成獨立 Probe VSIX 實測：內建 Copilot Chat 對 `ICopilotService` 與 hooks 皆不可見，改以 MEF／Harness backend 訂閱可行。**`CopilotDescriptors.CopilotService` 與 `Microsoft.VisualStudio.Copilot.Interactions`（`CopilotDescriptors.InteractionService`／`ICopilotInteractionService`）在正式擴充套件中均未使用**；先期探針 `probes/CopilotApiProbe/` 已於 2026-12-28 移除（歷史紀錄保留於 Git commit `443952d`）。實測結論、事件語意與目前完成邊界請見[架構文件](../copilot-status-architecture.md)。

- 分析基準：Visual Studio 18 Community 18.13.1112.25693，Contracts 組件 `Microsoft.VisualStudio.Copilot.dll` 18.13.0.0（PublicKeyToken `b03f5f7f11d50a3a`）。
- 本文兩個方案都只適用於 **in-proc VSIX**（本擴充套件已是），且對應的 Brokered Service moniker 版本為 `0.3`；現行實驗性 Harness／MEF 主要來源則直接使用 `Microsoft.VisualStudio.Copilot.Core.dll` 與 `Microsoft.VisualStudio.Copilot.dll`（組件版本 `18.13.0.0`，標記為 `VSCOPILOT_API`／`VSCOPILOT_BACKEND`），並非使用 `0.3` moniker。
- 文中「需實測」為原始分析標記；2026-12-24 後的最新結論以[架構文件](../copilot-status-architecture.md)為準。

## 方案一：Brokered Service 訂閱（ICopilotService / ICopilotSession）

以 brokered service 取得 `ICopilotService`，再對 `ICopilotSession` 訂閱結構化事件流。這是有型別、有 XML 文件的 API，直接取代文字解析。

### 服務註冊與位置

| 項目 | 位置／值 |
| --- | --- |
| Contracts 組件 | `Common7\IDE\CommonExtensions\Microsoft\Microsoft.VisualStudio.Copilot.Contracts\Microsoft.VisualStudio.Copilot.dll`（含 `Microsoft.VisualStudio.Copilot.xml` 文件） |
| 公開描述器 | `Microsoft.VisualStudio.Copilot.CopilotDescriptors.CopilotService`，moniker `Microsoft.VisualStudio.Copilot` 0.3，`TypelessMessagePackDescriptor`（MessagePack） |
| ServiceHub 註冊 | `Microsoft.VisualStudio.Copilot.Service` 0.3，註冊於 `Microsoft.VisualStudio.Copilot.Vsix.pkgdef`（`IsServiceHub=1`、`ServiceLocation=Conversations.Service`、`audience=dword:00000003`） |
| out-of-proc host | `Conversations.Service\Microsoft.VisualStudio.Copilot.Service.servicehub.service.json`：`host=dotnet`、`version=0.3`、entryPoint `Microsoft.VisualStudio.Conversations.Service.ServiceFactory`（僅接受 moniker `Microsoft.VisualStudio.Copilot.Service`） |

呼叫端只面對 `IServiceBroker`；in-proc 匯出與 out-of-proc ServiceHub 之間的轉接對呼叫端透明。取得服務請一律使用 Contracts 組件的公開描述器，不要自行建構 moniker。

### 取得服務

```csharp
var container = await package.GetServiceAsync(typeof(SVsBrokeredServiceContainer))
	as IBrokeredServiceContainer;
IServiceBroker broker = container.GetFullAccessServiceBroker();

ICopilotService? copilot = await broker.GetProxyAsync<ICopilotService>(
	CopilotDescriptors.CopilotService, cancellationToken);
// 回傳的 proxy 與後續取得的 session 都必須 Dispose
```

### ICopilotService 重點成員

| 成員 | 說明 |
| --- | --- |
| `GetActiveChatSessionAsync(CancellationToken)` | 取得聊天視窗目前顯示中的 `ICopilotSession`；沒有時回傳 `null`。回傳執行個體由呼叫端負責 Dispose |
| `GetSessionAsync(CopilotSessionId, CancellationToken)` | 依 ID 取得 session；不存在回傳 `null` |
| `GetThreadsAsync(CancellationToken)` | 取得目前所有 thread（`CopilotThread`） |
| `StartSessionAsync(CopilotSessionOptions, CancellationToken)` | 建立無 UI 的 session |
| `EndSessionAsync(CopilotSessionId, CancellationToken)` | 結束 session |
| `GetQuotasAsync(CancellationToken)` | 查詢配額（`CopilotQuota`） |
| `ShowOutputLogsAsync(CancellationToken)` | 開啟 Copilot Output 視窗 |

`SubscribeToAvailabilityAsync`、`CheckAvailabilityAsync`、`GetCopilotSessionAsync` 已標記 `[Obsolete]`，不要使用。另有 `[Experimental("VSCOPILOT_BACKEND")]` 的後端模式成員（`CreateSessionAsync`、`SendRequestAsync(sessionId, message)` 等），屬驅動而非監測，本擴充用不到。

### ICopilotSession 訂閱 API

| 成員 | 說明 |
| --- | --- |
| `SubscribeStatusAsync(IObserver<CopilotSessionStatus>, CancellationToken)` | 訂閱 session 狀態；訂閱時立即收到一次目前狀態 |
| `SubscribeInteractionsAsync(IObserver<CopilotCollectionChangedArgs<CopilotInteraction>>, CancellationToken)` | 訂閱互動（提問與回應）新增／移除；訂閱時先送目前清單（非空時） |
| `GetInteractionsAsync(CancellationToken)` | 取得目前互動快照 |
| `SubscribeActiveInteractionListenerAsync(ICopilotActiveInteractionListener, CancellationToken)` | 訂閱進行中互動的串流更新 |

### 關鍵型別

- `CopilotSessionStatus`：`Available`／`UnavailableAuth`（登出）／`Closed`。
- `CopilotInteraction`（abstract record，`Union(0)=CopilotRequest`、`Union(1)=CopilotResponse`）：`CorrelationId`、`MessageId`、`Context`、`Content`、`Metadata`、`EventMessage`。
- `CopilotResponse`：另含 `SessionId`、`Author`、`Status`（`CopilotResponseStatus`）、`Model`、`Quotas`；回應執行個體為最終狀態，不再更新。
- `CopilotResponseStatus`：`Unknown`、`Success`、`Failure`、`ContentFilter`、`MaxTokens`、`UserHasNoChatAccess`、`OffTopic`、`ContentFilterSnippy`、`QuotaExceeded`、`PremiumQuotaExceeded`、`BillingNotConfigured`、`StoppedByHook`。
- `CopilotCollectionChangedArgs<T>`：`Action`（`CopilotCollectionChangedAction`）＋`Collection`；`Reset` 時 `Collection` 為完整新清單。
- `ICopilotActiveInteractionListener.OfferActiveInteractionAsync(participant, requestId, messageId)`：回應端通知有互動建立／更新；可回傳 `CopilotActiveInteractionContext` 內含 `ICopilotActiveInteraction`（`UpdatePartAsync`／`GetPartAsync`），串流回應另經選用介面 `ICopilotActiveResponse`（`ICopilotStreamingContentSink`）。

### 與本擴充狀態的對應

| 本擴充狀態 | 方案一訊號 | 備註 |
| --- | --- | --- |
| Working | `SubscribeInteractionsAsync` 收到 `CopilotRequest` 且對應 `CopilotResponse` 尚未出現；或 active interaction 串流進行中 | 需實測：工具執行期間互動串流的行為 |
| Waiting for an answer | 需實測：`ask_question` 工具呼叫期間的互動／active interaction 形態 | 方案二的工具 hook 較精確 |
| Waiting for permission | 需實測：權限確認在 active interaction 的確認 part（`CopilotPartState`／`CopilotConfirmationStatus`）如何呈現 | 方案二的工具 hook 較精確 |
| Succeeded | `CopilotResponse.Status == Success` | |
| Failed | `Status` 屬 `Failure`、`ContentFilter`、`MaxTokens`、`UserHasNoChatAccess`、`OffTopic`、`ContentFilterSnippy`、`QuotaExceeded`、`PremiumQuotaExceeded`、`BillingNotConfigured` | 錯誤細分比文字解析完整 |
| Cancelled | 需實測：`StoppedByHook` 是 hook 攔截而非使用者取消；使用者取消可能呈現為 session 關閉或互動被移除 | |
| 登入狀態 | `CopilotSessionStatus.UnavailableAuth` | 取代現行對登入狀態的間接推斷 |

### 限制與注意事項

- `GetActiveChatSessionAsync` 只涵蓋聊天視窗目前顯示的 session。本擴充需要多 session 聚合，須改以 `GetThreadsAsync`／`GetSessionAsync` 列舉後逐一訂閱，並自行維護 session 生命週期（Dispose、`Closed` 後重訂閱）。
- 介面版本 0.3、audience 限制，且部分成員標記 `[Experimental]`；微軟未承諾穩定性，升級 VS 時需以反編譯重新比對（見文末驗證方式）。
- 服務不可用時（例如登出），既有 `ICopilotSession` 一律失效，即使服務之後恢復可用也必須重新取得。
- inline 補全／NES 不在這套 API 範圍（與現行做法相同，不支援）。

## 方案二：實驗性 Hook API（ICopilotListener 家族）

以 hook 觀察（或攔截）Copilot 的生命週期決策點。與方案一互補：方案一給「互動層」事件，hook 給「工具呼叫層」的精確時機。

### 架構

- 基底介面 `ICopilotListener`：`GetConfigurationAsync()` 回傳 `CopilotListenerConfiguration { HookName, HookDisplayName, Hooks }`；`Hooks` 為 `CopilotHookType` 旗標，註冊後不可變更。
- `ICopilotSessionListener`（session／訊息生命週期）：
  - `OnBeforeSessionStartAsync(CopilotSessionStartArgs)` → `CopilotSessionStartResult`
  - `OnBeforeRequestSentAsync(CopilotRequestStartArgs)` → `CopilotRequestStartResult`（args 含即將送出的 `CopilotRequest`）
  - `OnAfterResponseEndsAsync(CopilotResponseEndArgs)` → `CopilotResponseEndResult`（args 含 `Response` 與 `ResponseEndHookActive`）
- `ICopilotToolListener`（工具呼叫）：
  - `OnBeforeToolInvocationAsync(CopilotPreToolInvocationArgs)` → `CopilotPreToolInvocationResult`
  - `OnToolInvocationCompletedAsync(CopilotPostToolInvocationArgs)` → `CopilotPostToolInvocationResult`（args 含 `Succeeded` 與 `Result`）
- 兩個 listener 皆標記 `[Experimental("VSCOPILOT_API")]` 且為 `[RpcMarshalable]` 介面。
- 註冊入口：`ICopilotRegistrationService.RegisterHookAsync(ServiceMoniker)`／`UnregisterHookAsync(ServiceMoniker)`；`ICopilotInteractionService : ICopilotRegistrationService`，由 `CopilotDescriptors.InteractionService`（moniker `Microsoft.VisualStudio.Copilot.Interactions` 0.3）取得，MEF 匯出註冊於 `MefExportedBrokeredServices.pkgdef`（`Audience=dword:10000003`）。

### CopilotHookType 旗標

| 旗標 | 值 | 對應回呼 |
| --- | --- | --- |
| `BeforeSessionStart` | 1 | `OnBeforeSessionStartAsync` |
| `BeforeRequestSent` | 2 | `OnBeforeRequestSentAsync` |
| `BeforeToolInvocation` | 4 | `OnBeforeToolInvocationAsync` |
| `AfterToolInvocation` | 8 | `OnToolInvocationCompletedAsync` |
| `AfterResponseEnds` | 0x10 | `OnAfterResponseEndsAsync` |

### Args／Result 型別

- `CopilotHookArgs`（基底）：`SessionId`。
- `CopilotToolHookArgs`：`ToolInfo`（`CopilotToolInfo`：`Name`、`ToolCallId`（`CopilotActionId`）、`Arguments`、`Description`）。
- `CopilotPreToolInvocationResult`：`Decision`（`PermissionDecision`：`Allow`／`Deny`／`Ask`）＋`Reason`（`Ask`／`Deny` 時需提供）。
- `CopilotHookResult`（基底）：`Continue`（預設 `true`；設 `false` 須附 `StopReason`，會中止整個請求／回應）。
- `CopilotResponseEndResult`／`CopilotPostToolInvocationResult`：`Decision`（`PostHookTypeDecision`，預設 `Allow`）。

### 註冊流程

```csharp
// 1. VSIX 內提供 listener 作為 brokered service（MEF 匯出或 IBrokeredServiceContainer.Proffer），
//    介面為 ICopilotToolListener／ICopilotSessionListener，並給予自訂 moniker。
[ExportBrokeredService("Heresy.CopilotStatusNotifier.Hook", "0.1")]
internal class CopilotStatusHook : ICopilotToolListener
{
	public Task<CopilotListenerConfiguration> GetConfigurationAsync(CancellationToken ct) =>
		Task.FromResult(new CopilotListenerConfiguration
		{
			HookName = "CopilotStatusNotifier",
			HookDisplayName = "Copilot Status Notifier",
			Hooks = CopilotHookType.BeforeToolInvocation | CopilotHookType.AfterToolInvocation,
		});

	// 純監測：回傳 Allow（聚合預設值，不會自動核准工具），Continue 維持 true
	public ValueTask<CopilotPreToolInvocationResult> OnBeforeToolInvocationAsync(
		CopilotPreToolInvocationArgs args, CancellationToken ct)
	{
		// args.SessionId、args.ToolInfo.Name／ToolCallId 可用於狀態追蹤
		return ValueTask.FromResult(new CopilotPreToolInvocationResult
		{
			Decision = new PreHookTypeDecision { Decision = PermissionDecision.Allow },
		});
	}

	public ValueTask<CopilotPostToolInvocationResult> OnToolInvocationCompletedAsync(
		CopilotPostToolInvocationArgs args, CancellationToken ct)
	{
		return ValueTask.FromResult(new CopilotPostToolInvocationResult());
	}

	public void Dispose() { }
}

// 2. 取得 ICopilotInteractionService 並註冊 hook moniker
var interactions = await broker.GetProxyAsync<ICopilotInteractionService>(
	CopilotDescriptors.InteractionService, cancellationToken);
await interactions.RegisterHookAsync(
	new ServiceMoniker("Heresy.CopilotStatusNotifier.Hook", new Version(0, 1)), cancellationToken);
```

### 與本擴充狀態的對應

| 本擴充狀態 | Hook 訊號 | 備註 |
| --- | --- | --- |
| Waiting for permission | `OnBeforeToolInvocationAsync` 於需要核准的工具上被呼叫 | 需實測：hook 呼叫時機與 UI 權限提示的先後；hook 的 `Decision` 是權限決策點之一，監測時必須回傳 `Allow` 才不會改變 Copilot 行為 |
| Waiting for an answer | `ask_question` 工具的 `OnBeforeToolInvocationAsync` → `OnToolInvocationCompletedAsync` 之間 | 與現行 `Questions asked`／`tool result` 配對語意相同，但改用 `ToolCallId` 結構化配對 |
| Working | 任一工具的 before → after 之間 | |
| 終態（成功／失敗） | `OnAfterResponseEndsAsync` 的 `args.Response.Status` | 需實測：agent 模式多回合工作是否每回合都觸發 |

### 限制與注意事項

- `[Experimental("VSCOPILOT_API")]`：實驗性 API，可能無預警變更或移除。
- hook 位於決策點上，**有能力改變 Copilot 行為**（核准／拒絕工具、修改請求、阻擋回應結束讓 agent 續跑）。監測用途必須：`Decision` 回傳 `Allow`、`Continue = true`、不觸碰 `Payload`；`OnAfterResponseEndsAsync` 對監測尤其危險，僅讀取 `Response`。
- 決策聚合語意（已由 `HookResultAggregator` 反編譯確認）：多個 hook 的結果以**最嚴格者勝**聚合（`Deny` > `Ask` > `Allow`），未註冊任何 hook 時的預設即為 `Allow`。因此監測用 hook 回傳 `Allow` 等同預設行為，**不會**自動核准原本需要使用者核准的工具；只有回傳 `Ask`／`Deny` 才會加嚴。
- listener 經 RPC 呼叫，dispatcher 逐一同步呼叫每個 listener，hook 逾時預設 5 分鐘（`CopilotListenerDispatcher.DefaultHookTimeout`）。實作不得拋出例外或長時間阻塞，否則可能拖慢或中斷 Copilot 回應管線。
- `RegisterHookAsync`／`UnregisterHookAsync` 需與 VSIX 的載入／卸載生命週期對齊，避免殘留註冊。

## 兩方案比較與建議組合

| 面向 | 方案一（訂閱） | 方案二（hook） |
| --- | --- | --- |
| 取得方式 | `CopilotDescriptors.CopilotService` → `ICopilotSession` 訂閱 | `CopilotDescriptors.InteractionService` → `RegisterHookAsync` |
| 涵蓋 | 互動層：請求／回應、終態 `Status`、登入狀態 | 工具層：工具呼叫前後、請求送出前、回應結束前 |
| 精確等待偵測 | 權限／提問等待需實測，訊號較間接 | `ask_question` 與權限決策點直接對應 |
| 行為風險 | 純唯讀 | 位於決策點，實作不當會改變 Copilot 行為 |
| 多 session | 需自行列舉 thread 並逐一訂閱 | args 帶 `SessionId`，天然區分 |
| 穩定性 | 版本 0.3、部分成員 `[Experimental]` | 整組 `[Experimental("VSCOPILOT_API")]` |

建議組合：**方案一為主幹**（結構化互動事件與終態判定，取代文字解析），**方案二補強**等待權限與等待回答的精確時機。兩者皆為實驗性介面，現行 Output 解析在 API 穩定前應保留為 fallback，並在偵測到 API 失效（取得 proxy 失敗、訂閱擲回）時自動退回。

## 官方文件狀態

截至 VS 18.13（2026-12 確認），這組 API **沒有任何公開官方文件**，唯一官方參考來源是隨 VS 安裝的 XML 文件註解：

| 來源 | 內容 |
| --- | --- |
| `Common7\IDE\CommonExtensions\Microsoft\Microsoft.VisualStudio.Copilot.Contracts\Microsoft.VisualStudio.Copilot.xml`（約 860 KB，333 個型別） | Contracts 組件全部型別的 XML 文件註解，涵蓋 `ICopilotService`、`ICopilotSession`、`ICopilotInteractionService`、`ICopilotListener`、`ICopilotToolListener`、`CopilotDescriptors` 等；`CommonExtensions\Microsoft\Microsoft.VisualStudio.Copilot.Contracts\` 下另有各語系版本（含 `zh-Hant`） |
| Microsoft Learn | 查無此組 API 的頁面。搜尋到的「Hooks」文件屬 Microsoft Copilot Studio（不同產品）；brokered service 相關頁面（use-and-provide-brokered-services、how-to-provide-brokered-service、troubleshoot-brokered-services）僅為通用 VS SDK 背景知識 |
| GitHub | microsoft 官方組織無使用 `ICopilotInteractionService`／`CopilotDescriptors` 的公開範例或程式碼 |
| `VisualStudioServices.VS2026Services` | 已反編譯確認**不含** Copilot 描述器；取得 Copilot 服務的唯一官方進入點就是 Contracts 組件的 `CopilotDescriptors` |

另注意：同資料夾的 `Microsoft.VisualStudio.Extensibility.Copilot.dll`（含 `CopilotAgentProvider`、`CopilotSdkAgent`、`CopilotSdkPluginProvider` 等）是 VisualStudio.Extensibility 模型的 **agent 撰寫 API**（提供 agent／plugin／skill 給 Copilot 呼叫），與狀態監測無關，且未隨附 XML 文件。

## 驗證方式

反編譯比對（ilspycmd）：

```powershell
$dll = "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\Microsoft.VisualStudio.Copilot.Contracts\Microsoft.VisualStudio.Copilot.dll"
ilspycmd $dll -t Microsoft.VisualStudio.Copilot.ICopilotService
ilspycmd $dll -t Microsoft.VisualStudio.Copilot.ICopilotSession
ilspycmd $dll -t Microsoft.VisualStudio.Copilot.ICopilotListener
```

升級 VS 後需實測的項目：

1. `GetProxyAsync<ICopilotService>(CopilotDescriptors.CopilotService)` 是否成功；moniker 與版本是否仍為 0.3。
2. `SubscribeInteractionsAsync` 在 agent 模式工具執行、權限提示、提問等待時的事件序列。
3. `CopilotResponse.Status` 對成功／失敗／取消的實際值（特別是取消）。
4. hook 的 `OnBeforeToolInvocationAsync` 與 UI 權限提示的先後關係，以及回傳預設放行是否完全不影響行為。
5. 多 session（多個 agent 工作並行）時 `GetThreadsAsync` 的回傳與各 session 訂閱的獨立性。
