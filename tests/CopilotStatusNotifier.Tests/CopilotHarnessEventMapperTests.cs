using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotHarnessEventMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void SessionObserved_ReplacementAbortsActiveTurnAndResetsCorrelation()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(CopilotHarnessObservationKind.SessionObserved));
        mapper.Map(Observation(CopilotHarnessObservationKind.RespondingStarted));
        mapper.Map(Observation(CopilotHarnessObservationKind.ToolStarted, toolCallId: "tool-1", toolName: "powershell"));

        var events = mapper.Map(Observation(
            CopilotHarnessObservationKind.SessionObserved,
            isReplacement: true));

        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.SessionAborted, CopilotEventKind.SessionOpened },
            events.Select(e => e.Kind).ToArray());
        Assert.IsTrue(events.All(e => e.SessionId == Session1));
    }

    [TestMethod]
    public void RespondingStartedAndStopped_MapToSessionLifecycle()
    {
        var mapper = new CopilotHarnessEventMapper();

        var started = mapper.Map(Observation(CopilotHarnessObservationKind.RespondingStarted));
        var stopped = mapper.Map(Observation(CopilotHarnessObservationKind.RespondingStopped));

        Assert.AreEqual(CopilotEventKind.SendStarted, started.Single().Kind);
        Assert.AreEqual(Session1, started.Single().SessionId);
        Assert.AreEqual(CopilotEventKind.SessionIdle, stopped.Single().Kind);
        Assert.AreEqual(Session1, stopped.Single().SessionId);
    }

    [TestMethod]
    public void ToolLifecycle_MapsWithSessionAndIgnoresUnknownTerminal()
    {
        var mapper = new CopilotHarnessEventMapper();

        var started = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "tool-1",
            toolName: "powershell"));
        var duplicate = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "tool-1",
            toolName: "powershell"));
        var unknown = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "missing",
            result: "Succeeded"));
        var completed = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "tool-1",
            result: "Succeeded"));

        Assert.AreEqual(CopilotEventKind.ToolStarted, started.Single().Kind);
        Assert.AreEqual(Session1, started.Single().SessionId);
        Assert.AreEqual("tool-1", started.Single().ToolCallId);
        Assert.AreEqual(0, duplicate.Count);
        Assert.AreEqual(0, unknown.Count);
        Assert.AreEqual(CopilotEventKind.ToolCompleted, completed.Single().Kind);
        Assert.AreEqual(Session1, completed.Single().SessionId);
        Assert.AreEqual(true, completed.Single().Success);
    }

    [TestMethod]
    public void ToolAbandoned_EmitsCompletionAndAbort()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "tool-1",
            toolName: "powershell"));

        var events = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "tool-1",
            result: "Abandoned"));

        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.ToolCompleted, CopilotEventKind.AbortObserved },
            events.Select(e => e.Kind).ToArray());
        Assert.AreEqual(false, events[0].Success);
        Assert.IsTrue(events.All(e => e.SessionId == Session1));
    }

    [TestMethod]
    public void PermissionLifecycle_MapsWithSessionAndIgnoresUnknownTerminal()
    {
        var mapper = new CopilotHarnessEventMapper();

        var requested = mapper.Map(Observation(
            CopilotHarnessObservationKind.PermissionRequested,
            requestId: "request-1",
            toolCallId: "tool-1",
            toolName: "powershell"));
        var unknown = mapper.Map(Observation(
            CopilotHarnessObservationKind.PermissionCompleted,
            requestId: "missing",
            result: "Accepted"));
        var completed = mapper.Map(Observation(
            CopilotHarnessObservationKind.PermissionCompleted,
            requestId: "request-1",
            result: "Rejected"));

        Assert.AreEqual(CopilotEventKind.PermissionRequested, requested.Single().Kind);
        Assert.AreEqual(Session1, requested.Single().SessionId);
        Assert.AreEqual("request-1", requested.Single().RequestId);
        Assert.AreEqual(0, unknown.Count);
        Assert.AreEqual(CopilotEventKind.PermissionCompleted, completed.Single().Kind);
        Assert.AreEqual(Session1, completed.Single().SessionId);
        Assert.AreEqual("Rejected", completed.Single().Result);
    }

    [TestMethod]
    public void UserInputRequested_WhenAskQuestionToolAlreadyStarted_DoesNotDuplicateToolStart()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "tool-1",
            toolName: "ask_question"));

        var events = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "request-1"));

        Assert.AreEqual(CopilotEventKind.QuestionsAsked, events.Single().Kind);
        Assert.AreEqual(Session1, events.Single().SessionId);
    }

    [TestMethod]
    public void UserInputRequested_WithoutTool_CreatesAndCompletesSyntheticWait()
    {
        var mapper = new CopilotHarnessEventMapper();

        var requested = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "request-1"));
        var completed = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputCompleted,
            requestId: "request-1",
            result: "Answered"));

        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.ToolStarted, CopilotEventKind.QuestionsAsked },
            requested.Select(e => e.Kind).ToArray());
        Assert.AreEqual("input:request-1", requested[0].ToolCallId);
        Assert.AreEqual(ToolWaitKind.Answer, requested[0].Tool.WaitKind);
        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.AskQuestionCompleted, CopilotEventKind.ToolCompleted },
            completed.Select(e => e.Kind).ToArray());
        Assert.AreEqual("input:request-1", completed[0].ToolCallId);
        Assert.AreEqual(true, completed[1].Success);
    }

    [TestMethod]
    public void UserInputCancelled_CompletesSyntheticWaitAndAborts()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "request-1"));

        var events = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputCompleted,
            requestId: "request-1",
            result: "Cancelled"));

        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.AskQuestionCompleted, CopilotEventKind.ToolCompleted, CopilotEventKind.AbortObserved },
            events.Select(e => e.Kind).ToArray());
        Assert.AreEqual(false, events[1].Success);
    }

    [TestMethod]
    public void ResponseCompletedAndError_MapToExistingStateEvents()
    {
        var mapper = new CopilotHarnessEventMapper();

        var completed = mapper.Map(Observation(CopilotHarnessObservationKind.ResponseCompleted));
        var error = mapper.Map(Observation(
            CopilotHarnessObservationKind.ErrorObserved,
            result: "ProviderError"));

        Assert.AreEqual(CopilotEventKind.SendCompleted, completed.Single().Kind);
        Assert.AreEqual(Session1, completed.Single().SessionId);
        Assert.AreEqual(CopilotEventKind.ErrorObserved, error.Single().Kind);
        Assert.AreEqual(Session1, error.Single().SessionId);
    }

    [TestMethod]
    public void SessionRemoved_WhenActive_EmitsAbort()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(CopilotHarnessObservationKind.RespondingStarted));

        var events = mapper.Map(Observation(CopilotHarnessObservationKind.SessionRemoved));

        Assert.AreEqual(CopilotEventKind.SessionAborted, events.Single().Kind);
        Assert.AreEqual(Session1, events.Single().SessionId);
    }

    [TestMethod]
    public void SessionRemoved_WhenIdle_EmitsNothing()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(CopilotHarnessObservationKind.SessionObserved));

        var events = mapper.Map(Observation(CopilotHarnessObservationKind.SessionRemoved));

        Assert.AreEqual(0, events.Count);
    }

    [TestMethod]
    public void Reset_ClearsAllSessionCorrelation()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(CopilotHarnessObservationKind.RespondingStarted));
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "tool-1",
            toolName: "powershell"));

        mapper.Reset();
        var events = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "tool-1",
            result: "Succeeded"));

        Assert.AreEqual(0, events.Count);
    }

    [TestMethod]
    public void SyntheticUserInput_DuringActiveTool_CompletesWhenOwningToolCompletesWithoutUserInputCompleted()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-1",
            toolName: "debugger_continue"));
        mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "req-1"));

        var completed = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-1",
            result: "Succeeded"));
        var lateUserInputCompleted = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputCompleted,
            requestId: "req-1",
            result: "Dismissed"));

        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.ToolCompleted, CopilotEventKind.AskQuestionCompleted, CopilotEventKind.ToolCompleted },
            completed.Select(e => e.Kind).ToArray());
        Assert.AreEqual("call-1", completed[0].ToolCallId);
        Assert.AreEqual("input:req-1", completed[1].ToolCallId);
        Assert.AreEqual("input:req-1", completed[2].ToolCallId);
        Assert.AreEqual(true, completed[2].Success);
        Assert.AreEqual(0, lateUserInputCompleted.Count);
    }

    [TestMethod]
    public void SyntheticUserInput_DuringParallelTools_WaitsUntilAllOwningToolsComplete()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-1",
            toolName: "debugger_continue"));
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-2",
            toolName: "powershell"));
        mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "req-1"));

        var firstCompleted = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-2",
            result: "Succeeded"));
        var secondCompleted = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-1",
            result: "Succeeded"));

        Assert.AreEqual(CopilotEventKind.ToolCompleted, firstCompleted.Single().Kind);
        Assert.AreEqual("call-2", firstCompleted.Single().ToolCallId);
        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.ToolCompleted, CopilotEventKind.AskQuestionCompleted, CopilotEventKind.ToolCompleted },
            secondCompleted.Select(e => e.Kind).ToArray());
        Assert.AreEqual("call-1", secondCompleted[0].ToolCallId);
        Assert.AreEqual("input:req-1", secondCompleted[1].ToolCallId);
        Assert.AreEqual("input:req-1", secondCompleted[2].ToolCallId);
    }

    [TestMethod]
    public void SyntheticUserInput_WithoutActiveTools_NotClearedByLaterToolCompletion()
    {
        var mapper = new CopilotHarnessEventMapper();
        mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "req-1"));
        mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-1",
            toolName: "powershell"));

        var toolCompleted = mapper.Map(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-1",
            result: "Succeeded"));
        var userInputCompleted = mapper.Map(Observation(
            CopilotHarnessObservationKind.UserInputCompleted,
            requestId: "req-1",
            result: "Answered"));

        Assert.AreEqual(CopilotEventKind.ToolCompleted, toolCompleted.Single().Kind);
        Assert.AreEqual("call-1", toolCompleted.Single().ToolCallId);
        CollectionAssert.AreEqual(
            new[] { CopilotEventKind.AskQuestionCompleted, CopilotEventKind.ToolCompleted },
            userInputCompleted.Select(e => e.Kind).ToArray());
        Assert.AreEqual("input:req-1", userInputCompleted[0].ToolCallId);
        Assert.AreEqual("input:req-1", userInputCompleted[1].ToolCallId);
    }

    [TestMethod]
    public void DebuggerContinueSequence_WithStateMachine_ReturnsToBusyAfterOrphanedAndCompletedInlineRequests()
    {
        var mapper = new CopilotHarnessEventMapper();
        var stateMachine = new CopilotStateMachine();

        void Apply(CopilotHarnessObservation observation)
        {
            foreach (var copilotEvent in mapper.Map(observation))
            {
                stateMachine.Process(copilotEvent, isForeground: true);
            }
        }

        Apply(Observation(CopilotHarnessObservationKind.RespondingStarted));
        Assert.AreEqual(CopilotActivity.Busy, stateMachine.GetSnapshot(Now).Activity);

        // Orphaned inline request during first debugger_continue
        Apply(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-1",
            toolName: "debugger_continue"));
        Apply(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "req-1"));
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, stateMachine.GetSnapshot(Now).Activity);

        Apply(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-1",
            result: "Succeeded"));
        Assert.AreEqual(CopilotActivity.Busy, stateMachine.GetSnapshot(Now).Activity);

        // Second debugger_continue with cancelled inline request
        Apply(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-2",
            toolName: "debugger_continue"));
        Apply(Observation(
            CopilotHarnessObservationKind.UserInputRequested,
            requestId: "req-2"));
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, stateMachine.GetSnapshot(Now).Activity);

        Apply(Observation(
            CopilotHarnessObservationKind.UserInputCompleted,
            requestId: "req-2",
            result: "Cancelled"));
        Apply(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-2",
            result: "Succeeded"));
        Assert.AreEqual(CopilotActivity.Busy, stateMachine.GetSnapshot(Now).Activity);

        // Subsequent tool work remains Busy
        Apply(Observation(
            CopilotHarnessObservationKind.ToolStarted,
            toolCallId: "call-3",
            toolName: "debugger_get_call_stack"));
        Assert.AreEqual(CopilotActivity.Busy, stateMachine.GetSnapshot(Now).Activity);

        Apply(Observation(
            CopilotHarnessObservationKind.ToolCompleted,
            toolCallId: "call-3",
            result: "Succeeded"));
        Assert.AreEqual(CopilotActivity.Busy, stateMachine.GetSnapshot(Now).Activity);
    }

    private static CopilotHarnessObservation Observation(
        CopilotHarnessObservationKind kind,
        string sessionId = Session1,
        string toolCallId = null,
        string toolName = null,
        string requestId = null,
        string result = null,
        bool isReplacement = false)
        => new()
        {
            Kind = kind,
            Timestamp = Now,
            SessionId = sessionId,
            ToolCallId = toolCallId,
            ToolName = toolName,
            RequestId = requestId,
            Result = result,
            IsReplacement = isReplacement,
        };
}