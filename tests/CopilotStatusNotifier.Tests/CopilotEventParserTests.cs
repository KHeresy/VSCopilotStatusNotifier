using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotEventParserTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string SessionId = "11111111-1111-1111-1111-111111111111";
    private readonly CopilotEventParser _parser = new();

    [TestMethod]
    public void ParseLine_SendStart_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[CliBackend Information] Send start. session={SessionId}, chatMode=(default)",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SendStarted, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
        Assert.AreEqual(Timestamp, result.Timestamp);
    }

    [TestMethod]
    public void ParseLine_SendStart_AcceptsTimestampedAndPlainLines()
    {
        var timestamped = _parser.ParseLine(
            $"19:33:46:162\t[CliBackend Information] Send start. session={SessionId}, promptChars=31",
            Timestamp);
        var plain = _parser.ParseLine(
            $"[CliBackend Information] Send start. session={SessionId}, promptChars=31",
            Timestamp);

        Assert.IsNotNull(timestamped);
        Assert.AreEqual(CopilotEventKind.SendStarted, timestamped.Kind);
        Assert.AreEqual(SessionId, timestamped.SessionId);
        Assert.IsNotNull(plain);
        Assert.AreEqual(CopilotEventKind.SendStarted, plain.Kind);
        Assert.AreEqual(SessionId, plain.SessionId);
    }

    [TestMethod]
    public void ParseLine_SendComplete_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[CliBackend Information] Send complete. session={SessionId}, elapsedMs=123",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SendCompleted, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
    }

    [TestMethod]
    public void ParseLine_SendFailed_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[CliBackend Information] Send failed. session={SessionId}, reason=unknown",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SendFailed, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
    }

    [TestMethod]
    public void ParseLine_AbortingSession_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[CliBackend Information] Aborting session {SessionId}. Send cancellation observed.",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SessionAborted, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
    }

    [TestMethod]
    public void ParseLine_ToolStart_ExtractsToolCallAndName()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=toolu_123 name=ask_question args={\"questions\":[]}",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ToolStarted, result.Kind);
        Assert.AreEqual("toolu_123", result.ToolCallId);
        Assert.AreEqual("ask_question", result.ToolName);
        Assert.AreEqual(ToolWaitKind.Answer, result.Tool.WaitKind);
    }

    [TestMethod]
    public void ParseLine_AskUserToolStart_MarksAnswerWait()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=f4af333a parent=1cf2e4a1 agent=-] ToolExecutionStart toolCallId=call_82245ef6e6094a1ea187cc6c name=ask_user args=\"{}\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ToolStarted, result.Kind);
        Assert.AreEqual("call_82245ef6e6094a1ea187cc6c", result.ToolCallId);
        Assert.AreEqual("ask_user", result.ToolName);
        Assert.AreEqual(ToolWaitKind.Answer, result.Tool.WaitKind);
        Assert.AreEqual("f4af333a", result.EventId);
        Assert.AreEqual("1cf2e4a1", result.ParentId);
    }

    [TestMethod]
    public void ParseLine_DebuggerWaitUI_MarksUserActionWaitAndPreservesMetadata()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=21a42413 parent=d1c3df69 agent=-] ToolExecutionStart toolCallId=call_336fb1d240ef42848c72f86f name=debugger_wait args=\"{\"temporaryBreakpoints\":[],\"waitMode\":\"WaitUI\",\"waitReason\":\"IssueReproduction\",\"logpointCount\":0}\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ToolStarted, result.Kind);
        Assert.AreEqual("debugger_wait", result.ToolName);
        Assert.AreEqual(ToolWaitKind.UserAction, result.Tool.WaitKind);
        Assert.AreEqual(result.Tool, result.WithSession(SessionId).Tool);
        Assert.AreEqual(result.Tool, result.WithOrigin(CopilotEventOrigin.Replay).Tool);
    }

    [TestMethod]
    public void ParseLine_DebuggerWaitWithoutWaitUI_OrAnotherTool_DoesNotMarkUserActionWait()
    {
        var otherWaitMode = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=call_1 name=debugger_wait args=\"{\"waitMode\":\"WaitForBreakpoint\"}\"",
            Timestamp);
        var unrelatedTool = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=call_2 name=other_tool args=\"{\"waitMode\":\"WaitUI\"}\"",
            Timestamp);

        Assert.IsNotNull(otherWaitMode);
        Assert.AreEqual(ToolWaitKind.None, otherWaitMode.Tool.WaitKind);
        Assert.IsNotNull(unrelatedTool);
        Assert.AreEqual(ToolWaitKind.None, unrelatedTool.Tool.WaitKind);
    }

    [TestMethod]
    public void ParseLine_DebuggerWaitNestedWaitMode_DoesNotMarkUserActionWait()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=call_1 name=debugger_wait args=\"{\"waitMode\":\"WaitForBreakpoint\",\"note\":\"{\\\"waitMode\\\":\\\"WaitUI\\\"}\"}\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(ToolWaitKind.None, result.Tool.WaitKind);
    }

    [TestMethod]
    public void ParseLine_DebuggerWaitEscapedArgs_MarksUserActionWait()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=call_1 name=debugger_wait args=\"{\\\"waitMode\\\":\\\"WaitUI\\\"}\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(ToolWaitKind.UserAction, result.Tool.WaitKind);
    }

    [TestMethod]
    public void ParseLine_DebuggerWaitMalformedArgs_DoesNotMarkUserActionWait()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionStart toolCallId=call_1 name=debugger_wait args=\"{not-json}\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(ToolWaitKind.None, result.Tool.WaitKind);
    }

    [TestMethod]
    public void ParseLine_ToolComplete_ExtractsSuccess()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] ToolExecutionComplete toolCallId=toolu_123 success=False",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ToolCompleted, result.Kind);
        Assert.AreEqual("toolu_123", result.ToolCallId);
        Assert.AreEqual(false, result.Success);
    }

    [TestMethod]
    public void ParseLine_QuestionsAsked_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[Conversations Information] [ask_question] Questions asked for session {SessionId}",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.QuestionsAsked, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
    }

    [TestMethod]
    public void ParseLine_UserInputRequested_IsQuestionsAskedWithEnvelope()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=e98ea372 parent=469dfcb3 agent=- ephemeral] UserInputRequestedEvent (type=user_input.requested)",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.QuestionsAsked, result.Kind);
        Assert.IsNull(result.SessionId);
        Assert.AreEqual("e98ea372", result.EventId);
        Assert.AreEqual("469dfcb3", result.ParentId);
        Assert.AreEqual("UserInputRequestedEvent", result.EventName);
        Assert.IsTrue(result.IsEphemeral);
    }

    [TestMethod]
    public void ParseLine_UserInputRequestedWithoutEnvelope_IsQuestionsAsked()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] UserInputRequestedEvent (type=user_input.requested)",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.QuestionsAsked, result.Kind);
        Assert.IsFalse(result.HasEnvelope);
    }

    [TestMethod]
    public void ParseLine_UserInputRequestedWireType_WithDifferentDisplayName_IsQuestionsAsked()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=e98ea372 parent=469dfcb3 agent=- ephemeral] SessionEvent (type=user_input.requested)",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.QuestionsAsked, result.Kind);
        Assert.AreEqual("SessionEvent", result.EventName);
    }

    [TestMethod]
    public void ParseLine_ToolShellOutputContainingUserInputRequested_IsActivityNotQuestionsAsked()
    {
        var lines = new[]
        {
            "08:20:40:967\t[CliBackend Information] << [id=542b9912 parent=f37ef01d agent=- ephemeral] ToolShellOutput toolCallId=call_310938647ee64b23a043f277 sequence=89 stream=stdout len=198 \" `UserInputRequestedEvent (type=user_input.requested)`（`q.log` 未輸出 `Questions asked`）。Parser 已同時支援兩者，並以 envelope parent chain 歸屬 session；`log_pattern` 的 `question-02`～`question-05` 分別涵蓋兩種情境的等待與回答。⏎\"",
            "08:20:55:962\t[CliBackend Information] << [id=d8df8431 parent=56007613 agent=- ephemeral] ToolShellOutput toolCallId=call_8b1022c44dba48ba88aefe1f sequence=50 stream=stdout len=212 \"CING`、`[confirmation] RESOLVED`、`[ask_question] Questions asked`、`UserInputRequestedEvent (type=user_input.requested)`、`tool result: name=ask_question`、`ExitPlanModeRequestedEvent`、`ExitPlanModeCompletedEvent`。⏎\"",
            "08:21:48:682\t[CliBackend Information] << [id=04e1f3ce parent=cebd8dbd agent=- ephemeral] ToolShellOutput toolCallId=call_b9737ede7a2b44ac9fc147af sequence=40 stream=stdout len=147 \"6189: [2026-12-23 07:45:56.780 CliBackend I] << [id=e98ea372 parent=469dfcb3 agent=- ephemeral] UserInputRequestedEvent (type=user_input.requested)\"",
        };
        var expectedIds = new[] { "542b9912", "d8df8431", "04e1f3ce" };

        for (var i = 0; i < lines.Length; i++)
        {
            var result = _parser.ParseLine(lines[i], Timestamp);

            Assert.IsNotNull(result, lines[i]);
            Assert.AreEqual(CopilotEventKind.ActivityObserved, result.Kind, lines[i]);
            Assert.AreEqual(expectedIds[i], result.EventId, lines[i]);
            Assert.AreEqual("ToolShellOutput", result.EventName, lines[i]);
        }
    }

    [TestMethod]
    public void ParseLine_PayloadWireType_DoesNotSpoofProgressEvent()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=spoof01 parent=parent01 agent=-] UnknownEvent payload=\"(type=tool.execution_progress)\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.Envelope, result.Kind);
        Assert.AreEqual("UnknownEvent", result.EventName);
    }

    [TestMethod]
    public void ParseLine_UserInputSurfacingAndResolved_AreNotQuestionsAsked()
    {
        var surfacing = _parser.ParseLine(
            "[CliBackend Information] [user-input] SURFACING requestId=1cadf02f02bb41a99cf5efe47782b90b choices=3 allowFreeform=True question=\"continue?\"",
            Timestamp);
        var resolved = _parser.ParseLine(
            "[CliBackend Information] [user-input] RESOLVED requestId=1cadf02f02bb41a99cf5efe47782b90b state=Answered source=LocalUser",
            Timestamp);

        Assert.IsNull(surfacing);
        Assert.IsNull(resolved);
    }

    [TestMethod]
    public void ParseLine_AskQuestionToolResult_ExtractsToolCallId()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [14] tool result: name=ask_question brokerCallId=toolu_123",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.AskQuestionCompleted, result.Kind);
        Assert.AreEqual("toolu_123", result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_AssistantProgress_IsRecognizedWithoutCapturingContent()
    {
        var progress = _parser.ParseLine(
            "[CliBackend Information] << [id=97a38650 parent=ff867f25 agent=- ephemeral] AssistantReasoningDelta reasoningId=83b15b5a-2c92-475d-a81a-2a6268fb2d3c +\"private response text\"",
            Timestamp);
        var unrelated = _parser.ParseLine(
            "[CliBackend Information] << [id=1805d93c parent=ff867f25 agent=- ephemeral] SessionToolsUpdatedEvent (type=session.tools_updated)",
            Timestamp);

        Assert.IsNotNull(progress);
        Assert.AreEqual(CopilotEventKind.ActivityObserved, progress.Kind);
        Assert.AreEqual("97a38650", progress.EventId);
        Assert.AreEqual("ff867f25", progress.ParentId);
        Assert.AreEqual(CopilotEventKind.Envelope, unrelated.Kind);
    }

    [TestMethod]
    public void ParseLine_SdkActivityEvents_AreRecognizedWithoutCapturingPayload()
    {
        var eventNames = new[]
        {
            "ToolExecutionProgress",
            "ToolExecutionPartialResultEvent",
            "ToolShellOutput",
            "AssistantToolCallDeltaEvent",
            "AssistantServerToolProgress",
            "AssistantStreamingDeltaEvent",
            "AssistantUsage",
            "ModelCallFinalResultEvent",
        };

        foreach (var eventName in eventNames)
        {
            var result = _parser.ParseLine(
                $"[CliBackend Information] << [id=activity01 parent=parent01 agent=- ephemeral] {eventName} payload=private",
                Timestamp);

            Assert.IsNotNull(result, eventName);
            Assert.AreEqual(CopilotEventKind.ActivityObserved, result.Kind, eventName);
            Assert.AreEqual("activity01", result.EventId, eventName);
            Assert.AreEqual("parent01", result.ParentId, eventName);
        }
    }

    [TestMethod]
    public void ParseLine_SdkActivityWireType_IsRecognizedWhenDisplayNameIsDifferent()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=activity02 parent=parent02 agent=-] VSActivity (type=tool.execution_progress) payload=private",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ActivityObserved, result.Kind);
        Assert.AreEqual("activity02", result.EventId);
        Assert.AreEqual("parent02", result.ParentId);
    }

    [TestMethod]
    public void ParseLine_TimestampedEnvelope_RetainsEventAttribution()
    {
        var result = _parser.ParseLine(
            "19:33:46:162\t[CliBackend Information] << [id=97a38650 parent=ff867f25 agent=- ephemeral] ModelCallStartEvent (type=model.call_start)",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.ActivityObserved, result.Kind);
        Assert.AreEqual("97a38650", result.EventId);
        Assert.AreEqual("ff867f25", result.ParentId);
        Assert.IsTrue(result.IsEphemeral);
    }

    [TestMethod]
    public void ParseLine_RealVsOutputEnvelope_MatchesToolAndIdleEvents()
    {
        var toolStart = _parser.ParseLine(
            "[CliBackend Information] << [id=3472a872 parent=1d49d0c4 agent=-] ToolExecutionStart toolCallId=call_op4J4waZ3XMDnTMP7dg2PSVR name=get_projects_in_solution args=\"{}\"",
            Timestamp);
        var toolComplete = _parser.ParseLine(
            "[CliBackend Information] << [id=1623cd1a parent=9c8d3800 agent=-] ToolExecutionComplete toolCallId=call_op4J4waZ3XMDnTMP7dg2PSVR success=True \"result\"",
            Timestamp);
        var assistantIdle = _parser.ParseLine(
            "[CliBackend Information] << [id=d1915b8a parent=b9868f40 agent=- ephemeral] AssistantIdleEvent (type=assistant.idle)",
            Timestamp);
        var sessionIdle = _parser.ParseLine(
            "[CliBackend Information] << [id=6176cb76 parent=b9868f40 agent=- ephemeral] SessionIdle",
            Timestamp);

        Assert.IsNotNull(toolStart);
        Assert.AreEqual(CopilotEventKind.ToolStarted, toolStart.Kind);
        Assert.AreEqual("call_op4J4waZ3XMDnTMP7dg2PSVR", toolStart.ToolCallId);
        Assert.AreEqual("get_projects_in_solution", toolStart.ToolName);

        Assert.IsNotNull(toolComplete);
        Assert.AreEqual(CopilotEventKind.ToolCompleted, toolComplete.Kind);
        Assert.AreEqual("call_op4J4waZ3XMDnTMP7dg2PSVR", toolComplete.ToolCallId);
        Assert.AreEqual(true, toolComplete.Success);

        Assert.IsNotNull(assistantIdle);
        Assert.AreEqual(CopilotEventKind.AssistantIdle, assistantIdle.Kind);
        Assert.IsNotNull(sessionIdle);
        Assert.AreEqual(CopilotEventKind.SessionIdle, sessionIdle.Kind);
    }

    [TestMethod]
    public void ParseLine_RealVsOutputAskQuestionToolResult_WithoutEnvelope_ExtractsToolCallId()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] tool result: name=ask_question brokerCallId=call_qU90RB6HABO8ht6ZMzXMCwh6 isError=False isRejected=False \"answer\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.AskQuestionCompleted, result.Kind);
        Assert.AreEqual("call_qU90RB6HABO8ht6ZMzXMCwh6", result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_RealVsOutputSendStart_ExtractsSessionId()
    {
        var result = _parser.ParseLine(
            $"[CliBackend Information] Send start. session={SessionId}, promptChars=64, chatMode=(default), conversationMode=interactive, agentMode=Interactive.",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SendStarted, result.Kind);
        Assert.AreEqual(SessionId, result.SessionId);
    }

    [TestMethod]
    public void ParseLine_PermissionRequested_CustomTool_IsEnvelopeNotWaitingPermission()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=1f0bc20c parent=057c9aa1 agent=-] PermissionRequested requestId=req_1 kind=custom-tool toolCallId=toolu_123 title=Run MCP tool",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.Envelope, result.Kind);
        Assert.IsTrue(result.HasEnvelope);
        Assert.AreEqual("1f0bc20c", result.EventId);
        Assert.AreEqual("057c9aa1", result.ParentId);
        Assert.IsNull(result.RequestId);
        Assert.IsNull(result.PermissionKind);
        Assert.IsNull(result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_PermissionRequested_Shell_IsWaitingPermission()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=1f0bc20c parent=057c9aa1 agent=-] PermissionRequested requestId=req_1 kind=shell toolCallId=toolu_123 title=Remove-Item secret.txt",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionRequested, result.Kind);
        Assert.IsTrue(result.HasEnvelope);
        Assert.AreEqual("1f0bc20c", result.EventId);
        Assert.AreEqual("057c9aa1", result.ParentId);
        Assert.AreEqual("req_1", result.RequestId);
        Assert.AreEqual("shell", result.PermissionKind);
        Assert.AreEqual("toolu_123", result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_PermissionRequested_Read_IsWaitingPermission()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=3b819618 parent=6bdd61d4 agent=-] PermissionRequested requestId=8d2d4fbd-a26b-4e36-90eb-1bf7431a797a kind=read toolCallId=call_566e6b8b5cc84626a3c4aded title=Read S:\\_mcp\\LookingGlass\\package.json: \"Read file: S:\\_mcp\\LookingGlass\\package.json\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionRequested, result.Kind);
        Assert.IsTrue(result.HasEnvelope);
        Assert.AreEqual("3b819618", result.EventId);
        Assert.AreEqual("6bdd61d4", result.ParentId);
        Assert.AreEqual("8d2d4fbd-a26b-4e36-90eb-1bf7431a797a", result.RequestId);
        Assert.AreEqual("read", result.PermissionKind);
        Assert.AreEqual("call_566e6b8b5cc84626a3c4aded", result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_PermissionRequested_Url_IsWaitingPermission()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=1f0bc20c parent=057c9aa1 agent=-] PermissionRequested requestId=req_1 kind=url toolCallId=toolu_123 title=Fetch URL: \"https://example.com\"",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionRequested, result.Kind);
        Assert.AreEqual("req_1", result.RequestId);
        Assert.AreEqual("url", result.PermissionKind);
        Assert.AreEqual("toolu_123", result.ToolCallId);
    }

    [TestMethod]
    public void ParseLine_PermissionCompleted_ExtractsRequestIdAndResult()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] << [id=1f0bc20d parent=057c9aa1 agent=-] PermissionCompleted requestId=req_1 result=denied-interactively-by-user",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionCompleted, result.Kind);
        Assert.IsTrue(result.HasEnvelope);
        Assert.AreEqual("1f0bc20d", result.EventId);
        Assert.AreEqual("057c9aa1", result.ParentId);
        Assert.AreEqual("req_1", result.RequestId);
        Assert.AreEqual("denied-interactively-by-user", result.Result);
    }

    [TestMethod]
    public void ParseLine_BrokerConfirmSurfacing_ExtractsBrokerCallIdAndTool()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] [broker-confirm] SURFACING entry requestId=702096996a3043178c4b11b9c85d7bc8 tool=mcp_DeepWiki_ask_wiki_question brokerCallId=chatcmpl-tool-a7a4bad60b7b84ae.",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionRequested, result.Kind);
        Assert.AreEqual("chatcmpl-tool-a7a4bad60b7b84ae", result.RequestId);
        Assert.AreEqual("chatcmpl-tool-a7a4bad60b7b84ae", result.ToolCallId);
        Assert.AreEqual("mcp_DeepWiki_ask_wiki_question", result.PermissionKind);
    }

    [TestMethod]
    public void ParseLine_ConfirmationResolved_ExtractsBrokerCallIdAndResult()
    {
        var result = _parser.ParseLine(
            "[CliBackend Information] [confirmation] RESOLVED tool=mcp_DeepWiki_ask_wiki_question brokerCallId=chatcmpl-tool-a7a4bad60b7b84ae state=Accepted source=LocalUser -> Accepted",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.PermissionCompleted, result.Kind);
        Assert.AreEqual("chatcmpl-tool-a7a4bad60b7b84ae", result.RequestId);
        Assert.AreEqual("chatcmpl-tool-a7a4bad60b7b84ae", result.ToolCallId);
        Assert.AreEqual("Accepted", result.Result);
    }

    [TestMethod]
    public void ParseLine_SdkSessionException_IsRecognized()
    {
        var result = _parser.ParseLine(
            "[CliBackend Warning] SDK session exception: System.IO.IOException: Communication error with Copilot CLI: Request session.commands.invoke failed with message: host-rethrow: 404 Not Found",
            Timestamp);

        Assert.IsNotNull(result);
        Assert.AreEqual(CopilotEventKind.SessionException, result.Kind);
    }

    [TestMethod]
    public void ParseLine_ExitPlanModeEvents_AreRecognized()
    {
        var requested = _parser.ParseLine(
            "[CliBackend Information] << [14] ExitPlanModeRequestedEvent",
            Timestamp);
        var completed = _parser.ParseLine(
            "[CliBackend Information] << [14] ExitPlanModeCompletedEvent",
            Timestamp);

        Assert.IsNotNull(requested);
        Assert.AreEqual(CopilotEventKind.ExitPlanModeRequested, requested.Kind);
        Assert.IsNotNull(completed);
        Assert.AreEqual(CopilotEventKind.ExitPlanModeCompleted, completed.Kind);
    }

    [TestMethod]
    public void ParseLine_ModelFailureAndRetry_AreRecognized()
    {
        var failure = _parser.ParseLine(
            "[CliBackend Information] << [14] ModelCallFailureEvent",
            Timestamp);
        var retry = _parser.ParseLine(
            "[CliBackend Information] << [14] AssistantTurnRetryEvent",
            Timestamp);

        Assert.IsNotNull(failure);
        Assert.AreEqual(CopilotEventKind.ModelCallFailed, failure.Kind);
        Assert.IsNotNull(retry);
        Assert.AreEqual(CopilotEventKind.AssistantTurnRetry, retry.Kind);
    }

    [TestMethod]
    public void ParseLine_SessionError_IsRecognized()
    {
        var infoLine = _parser.ParseLine(
            "[CliBackend Information] << [id=c863dc97 parent=05aaf1cc agent=-] SessionError query/: 400 Bad Request",
            Timestamp);
        var sdkLine = _parser.ParseLine(
            "[CliBackend Error] SDK SessionErrorEvent: kind=BadRequest, status=400, code=(none), providerCallId=(none), message=400 Bad Request",
            Timestamp);
        var rateLimitLine = _parser.ParseLine(
            "[CliBackend Information] << [id=7d6185b1 parent=7e0a6396 agent=-] SessionError rate_limit/: 429 Rate limit reached",
            Timestamp);

        Assert.IsNotNull(infoLine);
        Assert.AreEqual(CopilotEventKind.SessionError, infoLine.Kind);
        Assert.IsNotNull(sdkLine);
        Assert.AreEqual(CopilotEventKind.SessionError, sdkLine.Kind);
        Assert.IsNotNull(rateLimitLine);
        Assert.AreEqual(CopilotEventKind.SessionError, rateLimitLine.Kind);
    }

    [TestMethod]
    public void ParseLine_IdleEvents_AreRecognized()
    {
        var sessionIdle = _parser.ParseLine(
            "[CliBackend Information] << [14] SessionIdle",
            Timestamp);
        var assistantIdle = _parser.ParseLine(
            "[CliBackend Information] << [14] AssistantIdleEvent",
            Timestamp);

        Assert.IsNotNull(sessionIdle);
        Assert.AreEqual(CopilotEventKind.SessionIdle, sessionIdle.Kind);
        Assert.IsNotNull(assistantIdle);
        Assert.AreEqual(CopilotEventKind.AssistantIdle, assistantIdle.Kind);
    }

    [TestMethod]
    public void ParseLine_NestedEventText_DoesNotMatch()
    {
        var result = _parser.ParseLine(
            "tool output: [CliBackend Information] << [14] ErrorEvent",
            Timestamp);

        Assert.IsNull(result);
    }

    [TestMethod]
    public void ParseLine_NestedSendStartText_DoesNotMatch()
    {
        var result = _parser.ParseLine(
            $"tool output: [CliBackend Information] Send start. session={SessionId}",
            Timestamp);

        Assert.IsNull(result);
    }

    [TestMethod]
    public void ParseLine_UnknownLine_ReturnsNull()
    {
        Assert.IsNull(_parser.ParseLine("some unrelated output", Timestamp));
        Assert.IsNull(_parser.ParseLine(string.Empty, Timestamp));
        Assert.IsNull(_parser.ParseLine(null, Timestamp));
    }
}