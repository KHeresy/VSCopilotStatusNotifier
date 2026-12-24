using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotStateMachineTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";
    private const string UnknownSession = "33333333-3333-3333-3333-333333333333";

    [TestMethod]
    public void SendStarted_ShowsBusy()
    {
        var machine = new CopilotStateMachine();

        machine.Process(Start(Session1, Now), true);
        var snapshot = machine.GetSnapshot(Now);

        Assert.AreEqual(CopilotActivity.Busy, snapshot.Activity);
        Assert.AreEqual(1, snapshot.ActiveSessionCount);
        Assert.IsFalse(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void SendCompleted_InForeground_ShowsSuccessUntilAcknowledged()
    {
        var machine = new CopilotStateMachine();

        machine.Process(Start(Session1, Now), true);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);

        machine.AcknowledgeTerminal();

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void SendCompleted_InBackground_RetainsSuccessUntilAcknowledged()
    {
        var machine = new CopilotStateMachine();

        machine.Process(Start(Session1, Now), false);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);

        machine.AcknowledgeTerminal();

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void NewSendStarted_ReplacesPreviousTerminal()
    {
        var machine = new CopilotStateMachine();

        machine.Process(Start(Session1, Now), false);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), false);
        machine.Process(Start(Session2, Now.AddSeconds(2)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(2));

        Assert.AreEqual(CopilotActivity.Busy, snapshot.Activity);
        Assert.IsFalse(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void AskQuestion_WaitsForAnswerThenResumesBusy()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_1", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(CopilotEvent.ForAskQuestionComplete(Now.AddSeconds(3), "toolu_1"), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);

        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(4), "toolu_1", true), true);
        machine.Process(Complete(Session1, Now.AddSeconds(5)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(5)).Activity);
    }

    [TestMethod]
    public void AskQuestion_ToolCompleteAlsoClearsWait()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_1", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);
        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(3), "toolu_1", true), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void DuplicateQuestionStart_DoesNotCaptureALaterAnonymousWait()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        var firstTool = CopilotEvent.ForToolStart(Now, "Tool_1", "ask_question", ToolWaitKind.Answer);
        machine.Process(firstTool, true);
        machine.Process(firstTool, true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now, "tool_1"), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);

        machine.Process(CopilotEvent.ForToolComplete(Now, "TOOL_1", true), true);
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now).Activity);

        machine.Process(CopilotEvent.ForToolStart(Now, "tool_2", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForToolComplete(Now, "tool_2", true), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void MultipleQuestions_CompleteIndependentlyAndIgnoreToolIdCase()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "Question_A", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "Question_B", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);

        machine.Process(CopilotEvent.ForToolComplete(Now, "QUESTION_A", true), true);
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now).Activity);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now, "question_b"), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void UnknownQuestionResult_DoesNotClearAnAmbiguousAnonymousWait()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "known", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now, "unknown"), true);
        machine.Process(CopilotEvent.ForToolComplete(Now, "known", true), true);

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now).Activity);
        machine.Process(CopilotEvent.ForToolStart(Now, "later", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now, "later"), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void AnonymousQuestionResult_StillCompletesWhenItIsTheOnlyCandidate()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now, "tool_without_start"), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void OverlappingWaits_RestoreLowerPriorityWaitsAfterEachCompletion()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "action_a", "debugger_wait", ToolWaitKind.UserAction), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "action_b", "debugger_wait", ToolWaitKind.UserAction), true);
        machine.Process(CopilotEvent.ForPermissionRequest(Now, "permission", "shell", "action_a"), true);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);

        machine.Process(CopilotEvent.ForToolStart(Now, "question", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now, Session1), true);
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now).Activity);
        for (var i = 0; i < 4; i++) machine.BeginPoll();
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.Process(CopilotEvent.ForPermissionComplete(Now.AddSeconds(1), "permission", "approved"), true);
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
        machine.Process(CopilotEvent.ForAskQuestionComplete(Now.AddSeconds(1), "question"), true);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(1), "action_b", true), true);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(1), "action_a", true), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void DuplicatePermissionRequest_DoesNotRestartConfirmation()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForPermissionRequest(Now, "Request_A", "shell", "tool"), true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.Process(CopilotEvent.ForPermissionRequest(Now.AddMilliseconds(500), "request_a", "shell", "tool"), true);
        machine.BeginPoll();
        machine.BeginPoll();

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddMilliseconds(999)).Activity);
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
        machine.Process(CopilotEvent.ForPermissionComplete(Now.AddSeconds(1), "REQUEST_A", "approved"), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void PendingPermissionAndPlan_ProtectFromTimeoutWithoutHidingActionWait()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now, "action", "debugger_wait", ToolWaitKind.UserAction), true);
        machine.Process(CopilotEvent.ForPermissionRequest(Now, "request", "shell", "action"), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ExitPlanModeRequested, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now), true);
        machine.Tick(Now.AddMinutes(31), true);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddMinutes(31)).Activity);

        machine.Process(CopilotEvent.ForToolComplete(Now.AddMinutes(31), "action", true), true);
        machine.Tick(Now.AddMinutes(31), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddMinutes(31)).Activity);
        for (var i = 0; i < 4; i++) machine.BeginPoll();
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddMinutes(31)).Activity);
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddMinutes(31) + TimeSpan.FromSeconds(1)).Activity);
    }

    [TestMethod]
    public void DebuggerWaitUI_WaitsForActionThenResumesBusyOnToolCompletion()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "call_wait", "debugger_wait", ToolWaitKind.UserAction), true);

        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(2), "call_wait", true), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void DebuggerWaitWithoutWaitUI_RemainsBusy()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "call_wait", "debugger_wait"), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void WaitingForAction_IsNotClearedByIdleOrStaleTimeouts()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "call_wait", "debugger_wait", ToolWaitKind.UserAction), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(2)), true);
        machine.Tick(Now.AddSeconds(20), true);

        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddSeconds(20)).Activity);

        machine.Tick(Now.AddMinutes(31), true);

        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now.AddMinutes(31)).Activity);
    }

    [TestMethod]
    public void WaitingForAction_FinalizationAndResetClearTheWait()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "call_wait", "debugger_wait", ToolWaitKind.UserAction), true);
        machine.Process(Complete(Session1, Now.AddSeconds(2)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Reset();

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void PermissionRequest_ShowsWaitingOnlyAfterGracePeriod()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1000)).Activity);

        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1000)).Activity);

        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(2), "req_1", "approved"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void MultiplePermissionRequests_OnlyClearMatchingRequest()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForPermissionRequest(Now, "request_1", "shell", null), true);
        machine.Process(CopilotEvent.ForPermissionRequest(Now, "request_2", "shell", null), true);
        for (var i = 0; i < 4; i++) machine.BeginPoll();
        var confirmed = Now.AddSeconds(1);

        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
        machine.Process(CopilotEvent.ForPermissionComplete(confirmed, "request_1", "approved"), true);
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
        machine.Process(CopilotEvent.ForPermissionComplete(confirmed, "request_2", "approved"), true);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(confirmed).Activity);
    }

    [TestMethod]
    public void PermissionRequest_RequiresMinimumDelayAfterPollConfirmation()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();

        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(999)).Activity);
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1000)).Activity);
    }

    [TestMethod]
    public void AutoApprovedPermission_SplitAcrossPolls_DoesNotShowWaiting()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "read", "toolu_1"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1100)).Activity);

        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1100)).Activity);

        machine.BeginPoll();
        machine.Process(
            CopilotEvent.ForPermissionComplete(
                Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1100),
                "req_1",
                "approved"),
            true);

        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1100)).Activity);
    }

    [TestMethod]
    public void AutoApprovedPermissionBatch_CompletionsAtConfirmationPoll_DoesNotShowWaiting()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);

        var requestedAt = Now.AddSeconds(1);
        machine.Process(
            CopilotEvent.ForPermissionRequest(requestedAt, "req_1", "read", "toolu_1"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(requestedAt, "req_2", "read", "toolu_2"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(requestedAt, "req_3", "read", "toolu_3"),
            true);

        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();

        var firstCompletionsAt = requestedAt.AddSeconds(1);
        machine.Process(
            CopilotEvent.ForPermissionComplete(firstCompletionsAt, "req_1", "approved"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionComplete(firstCompletionsAt, "req_2", "approved"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(firstCompletionsAt).Activity);

        machine.BeginPoll();
        var lastCompletionAt = firstCompletionsAt.AddMilliseconds(250);
        machine.Process(
            CopilotEvent.ForPermissionComplete(lastCompletionAt, "req_3", "approved"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(lastCompletionAt).Activity);
    }

    [TestMethod]
    public void PermissionRequest_ActivityAtConfirmationThreshold_WaitsForQuietPeriod()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "read", "toolu_1"),
            true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();

        var activityAt = Now.AddSeconds(2);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, activityAt), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(activityAt).Activity);
        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(activityAt + TimeSpan.FromMilliseconds(999)).Activity);
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(activityAt + TimeSpan.FromMilliseconds(1000)).Activity);
    }

    [TestMethod]
    public void PermissionRequest_QuietPeriodIsPerSession()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(Start(Session2, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "read", "toolu_1").WithSession(Session1),
            true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();

        var otherSessionActivityAt = Now.AddSeconds(2);
        machine.Process(
            CopilotEvent.ForSession(CopilotEventKind.SessionIdle, otherSessionActivityAt, Session2),
            true);

        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(otherSessionActivityAt).Activity);
    }

    [TestMethod]
    public void PermissionDenied_DoesNotFailSession()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(2), "req_1", "denied-interactively-by-user"),
            true);
        machine.Process(Complete(Session1, Now.AddSeconds(3)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void ShellPermission_ShowsWaitingAfterGraceAndClearsOnApproved()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(3), "req_1", "approved"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void ShellPermissionDenied_ThenAbortEvent_DoesNotCancelSession()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(2), "req_1", "denied-interactively-by-user"),
            true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AbortObserved, Now.AddSeconds(2) + TimeSpan.FromMilliseconds(300)), true);
        machine.Process(Complete(Session1, Now.AddSeconds(3)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void AbortEvent_AfterDenialWindow_StillCancelsSession()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);
        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(2), "req_1", "denied-interactively-by-user"),
            true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AbortObserved, Now.AddSeconds(8)), true);
        machine.Process(Complete(Session1, Now.AddSeconds(9)), true);

        Assert.AreEqual(CopilotActivity.Cancelled, machine.GetSnapshot(Now.AddSeconds(9)).Activity);
    }

    [TestMethod]
    public void SurfacedPermission_ShowsWaitingAfterGraceAndClearsOnResolved()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionSurfaced(Now.AddSeconds(1), "broker_call_1", "mcp_DeepWiki_ask_wiki_question"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(3), "broker_call_1", "Accepted", "broker_call_1"),
            true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void AutoResolvedPermissionWithoutSurfacing_DoesNotShowWaiting()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(1), "broker_call_1", "Accepted", "broker_call_1"),
            true);
        for (var i = 0; i < 4; i++) machine.BeginPoll();

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void SessionException_FailsActiveSessionImmediately()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionException, Now.AddSeconds(1)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void ExitPlanMode_ShowsWaitingAfterGraceAndClearsOnCompleted()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ExitPlanModeRequested, Now.AddSeconds(1)), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1000)).Activity);

        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(1) + TimeSpan.FromMilliseconds(1000)).Activity);

        machine.Process(CopilotEvent.Simple(CopilotEventKind.ExitPlanModeCompleted, Now.AddSeconds(2)), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void ToolFailure_DoesNotFailWholeSession()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_1", "shell"), true);
        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(2), "toolu_1", false), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(Complete(Session1, Now.AddSeconds(3)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void ModelFailureFollowedByRetry_DoesNotFail()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AssistantTurnRetry, Now.AddSeconds(2)), true);
        machine.Tick(Now.AddSeconds(4), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(4)).Activity);

        machine.Process(Complete(Session1, Now.AddSeconds(5)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(5)).Activity);
    }

    [TestMethod]
    public void ModelFailureThenIdle_InBackground_ShowsFailed()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), false);
        machine.Tick(Now.AddSeconds(4), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(4));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void ModelFailureThenIdle_InForeground_ShowsFailedUntilAcknowledged()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Tick(Now.AddSeconds(4), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(4));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void AbortingSession_InBackground_ShowsCancelledAndRaisesTerminalOnce()
    {
        var machine = new CopilotStateMachine();
        var terminalCount = 0;
        machine.TerminalReached += (_, args) =>
        {
            terminalCount++;
            Assert.AreEqual(CopilotTerminalOutcome.Cancelled, args.Outcome);
        };

        machine.Process(Start(Session1, Now), false);
        machine.Process(
            CopilotEvent.ForSession(CopilotEventKind.SessionAborted, Now.AddSeconds(1), Session1),
            false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AbortObserved, Now.AddSeconds(2)), false);
        machine.Tick(Now.AddSeconds(10), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(10));

        Assert.AreEqual(CopilotActivity.Cancelled, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
        Assert.AreEqual(1, terminalCount);
    }

    [TestMethod]
    public void SessionErrorThenIdle_InBackground_ShowsFailed()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionError, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AssistantIdle, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), false);
        machine.Tick(Now.AddSeconds(4), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(4));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void SessionErrorThenSendCompleted_InForeground_ShowsFailed()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionError, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AssistantIdle, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);

        machine.AcknowledgeTerminal();

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void ModelFailureThenSendCompleted_InBackground_ShowsFailed()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AssistantIdle, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), false);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void ErrorLogSequence_EndsInFailed()
    {
        var parser = new CopilotEventParser();
        var machine = new CopilotStateMachine();
        var lines = new[]
        {
            $"[CliBackend Information] Send start. session={Session1}, promptChars=4, chatMode=(default), conversationMode=interactive, agentMode=Interactive.",
            "[CliBackend Information] << [id=78265068 parent=64730462 agent=- ephemeral] ModelCallFailureEvent (type=model.call_failure)",
            "[CliBackend Information] << [id=c863dc97 parent=05aaf1cc agent=-] SessionError query/: 400 Bad Request",
            "[CliBackend Error] SDK SessionErrorEvent: kind=BadRequest, status=400, code=(none), providerCallId=(none), message=400 Bad Request",
            "[CliBackend Information] << [id=4edc915b parent=c863dc97 agent=- ephemeral] AssistantIdleEvent (type=assistant.idle)",
            "[CliBackend Information] << [id=3713d051 parent=c863dc97 agent=- ephemeral] SessionIdle",
            $"[CliBackend Information] Send complete. session={Session1}, elapsedMs=295.",
        };

        var timestamp = Now;
        foreach (var line in lines)
        {
            var copilotEvent = parser.ParseLine(line, timestamp);
            Assert.IsNotNull(copilotEvent, line);
            machine.Process(copilotEvent, true);
            timestamp = timestamp.AddMilliseconds(10);
        }

        var snapshot = machine.GetSnapshot(timestamp);
        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void AbortObservedThenSendCompleted_ShowsCancelled()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AbortObserved, Now.AddSeconds(1)), false);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Cancelled, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void AbortObservedThenIdle_CancelsAfterConfirmationDelay()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.AbortObserved, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), false);

        machine.Tick(Now.AddSeconds(2), false);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Tick(Now.AddSeconds(4), false);
        Assert.AreEqual(CopilotActivity.Cancelled, machine.GetSnapshot(Now.AddSeconds(4)).Activity);
    }

    [TestMethod]
    public void OverlappingSessions_AllMustFinishBeforeTerminal()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(Start(Session2, Now.AddSeconds(1)), true);
        machine.Process(Complete(Session1, Now.AddSeconds(2)), true);

        var snapshot = machine.GetSnapshot(Now.AddSeconds(2));
        Assert.AreEqual(CopilotActivity.Busy, snapshot.Activity);
        Assert.AreEqual(1, snapshot.ActiveSessionCount);

        machine.Process(Complete(Session2, Now.AddSeconds(3)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void OverlappingSessions_InBackground_ShowTerminalAfterLastCompletion()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddSeconds(1)), false);
        machine.Process(Complete(Session1, Now.AddSeconds(2)), false);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(Complete(Session2, Now.AddSeconds(3)), false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(3));

        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void IdleWithoutSendComplete_ClearsAsUnknownWithoutTerminal()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Tick(Now.AddSeconds(8), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(8));

        Assert.AreEqual(CopilotActivity.Idle, snapshot.Activity);
        Assert.IsFalse(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void WaitingQuestion_IsNotClearedByIdleTimeout()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_1", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(3)), true);
        machine.Tick(Now.AddSeconds(20), true);

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(20)).Activity);
    }

    [TestMethod]
    public void QuestionsAskedForUnknownSession_IsIgnored()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(1), UnknownSession), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(1)).Activity);
    }

    [TestMethod]
    public void PermissionRequestWithMultipleSessionsAndNoMapping_IsIgnored()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(Start(Session2, Now.AddSeconds(1)), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(2), "req_1", "shell", "unknown_tool"),
            true);

        Assert.AreEqual(
            CopilotActivity.Busy,
            machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void TerminalPriority_FailedWinsOverSucceeded()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddSeconds(1)), false);
        machine.Process(Complete(Session1, Now.AddSeconds(2)), false);
        machine.Process(
            CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now.AddSeconds(3), Session2),
            false);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(3));

        Assert.AreEqual(CopilotActivity.Failed, snapshot.Activity);
    }

    [TestMethod]
    public void ForegroundCompletion_ShowsTerminalForAllCompletedSessions()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddSeconds(1)), false);
        machine.Process(Complete(Session1, Now.AddSeconds(2)), false);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        machine.Process(Complete(Session2, Now.AddSeconds(3)), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(3));

        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void Reset_ClearsActiveAndTerminalState()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), false);
        machine.Process(Complete(Session1, Now.AddSeconds(1)), false);
        machine.Reset();
        var snapshot = machine.GetSnapshot(Now.AddSeconds(1));

        Assert.AreEqual(CopilotActivity.Idle, snapshot.Activity);
        Assert.IsFalse(snapshot.HasUnacknowledgedTerminal);
    }

    [TestMethod]
    public void SendStarted_SameSession_ResetsPreviousWaitAndMappings()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_old", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(2), "req_old", "shell", "toolu_old"),
            true);

        machine.Process(Start(Session1, Now.AddSeconds(3)), true);
        var snapshot = machine.GetSnapshot(Now.AddSeconds(3));

        Assert.AreEqual(CopilotActivity.Busy, snapshot.Activity);
        Assert.AreEqual(1, snapshot.ActiveSessionCount);

        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(4), "toolu_old", true), true);
        machine.Process(Complete(Session1, Now.AddSeconds(5)), true);

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(5)).Activity);
    }

    [TestMethod]
    public void QuestionsAskedBeforeToolStart_IsClaimedByToolStart()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(1), Session1), true);

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(1)).Activity);

        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(2), "toolu_1", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForToolComplete(Now.AddSeconds(3), "toolu_1", true), true);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
    }

    [TestMethod]
    public void QuestionContinuationAfterModelFailure_ClearsPendingFailure()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);
        machine.Tick(Now.AddSeconds(5), true);

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(5)).Activity);
    }

    [TestMethod]
    public void PermissionContinuationAfterModelFailure_ClearsPendingFailure()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(1)), true);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(1)), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(2), "req_1", "shell", "toolu_1"),
            true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.Tick(Now.AddSeconds(5), true);

        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddSeconds(5)).Activity);
    }

    [TestMethod]
    public void WaitingQuestion_IsNotRemovedByStaleSessionTimeout()
    {
        var machine = new CopilotStateMachine();
        machine.Process(Start(Session1, Now), true);
        machine.Process(CopilotEvent.ForToolStart(Now.AddSeconds(1), "toolu_1", "ask_question", ToolWaitKind.Answer), true);
        machine.Process(CopilotEvent.ForQuestionsAsked(Now.AddSeconds(2), Session1), true);
        machine.Tick(Now.AddMinutes(31), true);

        Assert.AreEqual(
            CopilotActivity.WaitingForAnswer,
            machine.GetSnapshot(Now.AddMinutes(31)).Activity);
    }

    [TestMethod]
    public void WaitingPermission_IsNotRemovedByStaleSessionTimeout()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        machine.Process(Start(Session1, Now), true);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            true);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        machine.Tick(Now.AddMinutes(31), true);

        Assert.AreEqual(
            CopilotActivity.WaitingForPermission,
            machine.GetSnapshot(Now.AddMinutes(31)).Activity);
    }

    private static CopilotEvent Start(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendStarted, timestamp, sessionId);

    private static CopilotEvent Complete(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendCompleted, timestamp, sessionId);
}