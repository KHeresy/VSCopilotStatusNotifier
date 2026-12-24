using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotMultiSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    private readonly CopilotEventParser _parser = new();

    [TestMethod]
    public void ParseLine_EnvelopeAndLifecycleMarkers_AreParsed()
    {
        var envelope = _parser.ParseLine(
            "[CliBackend Information] << [id=1805d93c parent=a5fecfdb agent=- ephemeral] SessionToolsUpdatedEvent (type=session.tools_updated)",
            Now);
        Assert.IsNotNull(envelope);
        Assert.AreEqual(CopilotEventKind.Envelope, envelope.Kind);
        Assert.AreEqual("1805d93c", envelope.EventId);
        Assert.AreEqual("a5fecfdb", envelope.ParentId);
        Assert.AreEqual("SessionToolsUpdatedEvent", envelope.EventName);
        Assert.IsTrue(envelope.IsEphemeral);

        var toolFailure = _parser.ParseLine(
            "[CliBackend Information] << [id=4208fda1 parent=954b7f94 agent=- ephemeral] ModelCallFailureEvent (type=model.call_failure)",
            Now);
        Assert.IsNotNull(toolFailure);
        Assert.AreEqual(CopilotEventKind.ModelCallFailed, toolFailure.Kind);
        Assert.AreEqual("4208fda1", toolFailure.EventId);
        Assert.AreEqual("954b7f94", toolFailure.ParentId);
        Assert.IsTrue(toolFailure.IsEphemeral);

        var sessionOpened = _parser.ParseLine(
            $"[CliBackend Information] [session-open] session={Session1} resuming CLI session agent='(default)' hooksConfigured=True.",
            Now);
        Assert.IsNotNull(sessionOpened);
        Assert.AreEqual(CopilotEventKind.SessionOpened, sessionOpened.Kind);
        Assert.AreEqual(Session1, sessionOpened.SessionId);

        var hydrating = _parser.ParseLine(
            $"[CliBackend Information] Hydrating listed session {Session2}.",
            Now);
        Assert.IsNotNull(hydrating);
        Assert.AreEqual(CopilotEventKind.HydratingSession, hydrating.Kind);
        Assert.AreEqual(Session2, hydrating.SessionId);

        var resuming = _parser.ParseLine(
            $"[CliBackend Information] [restore] resuming existing session {Session2}.",
            Now);
        Assert.IsNotNull(resuming);
        Assert.AreEqual(CopilotEventKind.RestoreResuming, resuming.Kind);
        Assert.AreEqual(Session2, resuming.SessionId);

        var reload = _parser.ParseLine(
            $"[CliBackend Information] [reload] provider configuration changed; replacing SDK session {Session2}.",
            Now);
        Assert.IsNotNull(reload);
        Assert.AreEqual(CopilotEventKind.Reload, reload.Kind);
        Assert.AreEqual(Session2, reload.SessionId);

        var replay = _parser.ParseLine(
            "[CliBackend Information] [restore] replaying 668 persisted event(s) into the firehose.",
            Now);
        Assert.IsNotNull(replay);
        Assert.AreEqual(CopilotEventKind.ReplayStarted, replay.Kind);
        Assert.AreEqual(668, replay.Count);

        var silentResume = _parser.ParseLine(
            $"[CliBackend Information] [restore] silent resume of session {Session2}; not replaying history.",
            Now);
        Assert.IsNotNull(silentResume);
        Assert.AreEqual(CopilotEventKind.SilentResume, silentResume.Kind);
        Assert.AreEqual(Session2, silentResume.SessionId);

        var rewindBoundary = _parser.ParseLine(
            "[CliBackend Information] Session snapshot rewind to 86b90b39-74a3-499a-a65e-992f7a252ed2.",
            Now);
        Assert.IsNotNull(rewindBoundary);
        Assert.AreEqual(CopilotEventKind.SessionRewindTo, rewindBoundary.Kind);
        Assert.AreEqual("86b90b39-74a3-499a-a65e-992f7a252ed2", rewindBoundary.BoundaryId);

        var rewindRemoved = _parser.ParseLine(
            "[CliBackend Information] Snapshot rewind removed 1 chat entries from boundary 86b90b39-74a3-499a-a65e-992f7a252ed2.",
            Now);
        Assert.IsNotNull(rewindRemoved);
        Assert.AreEqual(CopilotEventKind.SnapshotRewindRemoved, rewindRemoved.Kind);
        Assert.AreEqual(1, rewindRemoved.Count);
        Assert.AreEqual("86b90b39-74a3-499a-a65e-992f7a252ed2", rewindRemoved.BoundaryId);

        var truncated = _parser.ParseLine(
            $"[CliBackend Information] Restore truncated 11 event(s). session={Session1}, messageId=86b90b39-74a3-499a-a65e-992f7a252ed2.",
            Now);
        Assert.IsNotNull(truncated);
        Assert.AreEqual(CopilotEventKind.RestoreTruncated, truncated.Kind);
        Assert.AreEqual(Session1, truncated.SessionId);
        Assert.AreEqual(11, truncated.Count);
    }

    [TestMethod]
    public void ParseLine_SessionStartAndRewindEnvelopeEvents_AreRecognized()
    {
        var sessionStart = _parser.ParseLine(
            "[CliBackend Information] << [id=dfee61db parent=- agent=-] SessionStartEvent (type=session.start)",
            Now);
        Assert.IsNotNull(sessionStart);
        Assert.AreEqual(CopilotEventKind.SessionStart, sessionStart.Kind);
        Assert.AreEqual("dfee61db", sessionStart.EventId);
        Assert.AreEqual("-", sessionStart.ParentId);

        var rewind = _parser.ParseLine(
            "[CliBackend Information] << [id=9bc6bc57 parent=54572b46 agent=- ephemeral] SessionSnapshotRewindEvent (type=session.snapshot_rewind)",
            Now);
        Assert.IsNotNull(rewind);
        Assert.AreEqual(CopilotEventKind.SessionRewind, rewind.Kind);
        Assert.AreEqual("9bc6bc57", rewind.EventId);
        Assert.AreEqual("54572b46", rewind.ParentId);
        Assert.IsTrue(rewind.IsEphemeral);
    }

    [TestMethod]
    public void InterleavedRetries_AreAttributedToTheirOwnParentChains()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        OpenSession(machine, Session2, "bbbb0001", Now.AddSeconds(1));

        ProcessEnvelope(machine, "a1000001", "aaaa0001", "HookStartEvent (type=hook.start)", Now.AddSeconds(2));
        ProcessEnvelope(machine, "a1000002", "a1000001", "ModelCallFailureEvent (type=model.call_failure)", Now.AddSeconds(2));
        ProcessEnvelope(machine, "b1000001", "bbbb0001", "AssistantTurnRetryEvent (type=assistant.turn_retry)", Now.AddSeconds(3));

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
        Assert.AreEqual(0, machine.QuarantinedEventCount);

        Process(machine, SendComplete(Session1, Now.AddSeconds(4)));
        Process(machine, SendComplete(Session2, Now.AddSeconds(5)));

        Assert.AreEqual(2, terminals.Count);
        Assert.AreEqual(Session1, terminals[0].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Failed, terminals[0].Outcome);
        Assert.AreEqual(Session2, terminals[1].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[1].Outcome);
    }

    [TestMethod]
    public void ParentChains_AndIndependentCompletion_DoNotCrossContaminateSessions()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        OpenSession(machine, Session2, "bbbb0001", Now.AddSeconds(1));

        ProcessEnvelope(machine, "a2000001", "aaaa0001", "ModelCallFailureEvent (type=model.call_failure)", Now.AddSeconds(2));
        ProcessEnvelope(machine, "b2000001", "bbbb0001", "ModelCallFailureEvent (type=model.call_failure)", Now.AddSeconds(2));
        ProcessEnvelope(machine, "b2000002", "bbbb0001", "AssistantTurnRetryEvent (type=assistant.turn_retry)", Now.AddSeconds(3));
        ProcessEnvelope(machine, "b2000003", "bbbb0001", "AssistantIdleEvent (type=assistant.idle)", Now.AddSeconds(3));
        ProcessEnvelope(machine, "b2000004", "bbbb0001", "SessionIdle", Now.AddSeconds(3));

        machine.Tick(Now.AddSeconds(6), false);
        Assert.AreEqual(0, terminals.Count);

        Process(machine, SendComplete(Session2, Now.AddSeconds(6)));
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session2, terminals[0].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[0].Outcome);

        Process(machine, SendComplete(Session1, Now.AddSeconds(7)));
        Assert.AreEqual(2, terminals.Count);
        Assert.AreEqual(Session1, terminals[1].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Failed, terminals[1].Outcome);
    }

    [TestMethod]
    public void UnattributedEventWithMultipleActiveSessions_IsQuarantinedWithDiagnostic()
    {
        var machine = new CopilotStateMachine();
        var diagnostics = CaptureDiagnostics(machine);
        var terminals = CaptureTerminals(machine);

        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, Now.AddSeconds(2)), false);

        Assert.AreEqual(1, machine.QuarantinedEventCount);
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "Quarantine"));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
        Assert.AreEqual(2, machine.GetSnapshot(Now.AddSeconds(2)).ActiveSessionCount);

        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(3), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(3), Session2), false);
        Assert.AreEqual(2, terminals.Count);
        Assert.IsTrue(terminals.All(terminal => terminal.Outcome == CopilotTerminalOutcome.Succeeded));
    }

    [TestMethod]
    public void ConcurrentActionWaits_UseToolMappingsAndQuarantineUnknownCompletions()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);
        Process(machine, Start(Session1, Now));
        Process(machine, Start(Session2, Now));
        Process(machine, CopilotEvent.ForToolStart(Now, "action_1", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session1));
        Process(machine, CopilotEvent.ForToolStart(Now, "action_2", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session2));

        Process(machine, CopilotEvent.ForToolComplete(Now, "unknown", true));
        Assert.AreEqual(1, machine.QuarantinedEventCount);
        Process(machine, CopilotEvent.ForToolComplete(Now, "ACTION_1", true));
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);
        Process(machine, SendComplete(Session1, Now));
        Assert.AreEqual(Session1, terminals.Single().SessionId);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);
        Process(machine, CopilotEvent.ForToolComplete(Now, "action_2", true));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
        Process(machine, SendComplete(Session2, Now));
        CollectionAssert.AreEqual(new[] { Session1, Session2 }, terminals.Select(terminal => terminal.SessionId).ToArray());
    }

    [TestMethod]
    public void CollidingToolIds_QuarantineAmbiguousCompletionAndPreserveEachOwner()
    {
        var machine = new CopilotStateMachine();
        Process(machine, Start(Session1, Now));
        Process(machine, Start(Session2, Now));
        Process(machine, CopilotEvent.ForToolStart(Now, "same", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session1));
        Process(machine, CopilotEvent.ForToolStart(Now, "SAME", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session2));

        Process(machine, CopilotEvent.ForToolComplete(Now, "same", true));
        Assert.AreEqual(1, machine.QuarantinedEventCount);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);

        Process(machine, CopilotEvent.ForToolComplete(Now, "same", true).WithSession(Session1));
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);
        Process(machine, CopilotEvent.ForToolComplete(Now, "same", true));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, machine.QuarantinedEventCount);
    }

    [TestMethod]
    public void CollidingRequestIds_QuarantineAmbiguousCompletionAndPreserveEachOwner()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        Process(machine, Start(Session1, Now));
        Process(machine, Start(Session2, Now));
        Process(machine, CopilotEvent.ForPermissionRequest(Now, "same", "shell", null).WithSession(Session1));
        Process(machine, CopilotEvent.ForPermissionRequest(Now, "SAME", "shell", null).WithSession(Session2));
        for (var i = 0; i < 4; i++) machine.BeginPoll();
        var confirmed = Now.AddSeconds(1);

        Process(machine, CopilotEvent.ForPermissionComplete(confirmed, "same", "approved"));
        Assert.AreEqual(1, machine.QuarantinedEventCount);
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
        Process(machine, CopilotEvent.ForPermissionComplete(confirmed, "same", "approved").WithSession(Session1));
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
        Process(machine, CopilotEvent.ForPermissionComplete(confirmed, "same", "approved"));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(confirmed).Activity);
    }

    [TestMethod]
    public void InactiveAndReplayedStarts_DoNotCreateOwnersForLiveWaits()
    {
        foreach (var isReplay in new[] { false, true })
        {
            var machine = new CopilotStateMachine();
            machine.BeginPoll();
            Process(machine, Start(Session1, Now));
            Process(machine, Start(Session2, Now));
            Process(machine, CopilotEvent.ForToolStart(Now, "call", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session1));
            Process(machine, CopilotEvent.ForPermissionRequest(Now, "request", "shell", null).WithSession(Session1));

            if (isReplay)
            {
                Process(machine, CopilotEvent.ForReplayStarted(Now, 10));
            }

            var otherSession = isReplay ? Session2 : "33333333-3333-3333-3333-333333333333";
            Process(machine, CopilotEvent.ForToolStart(Now, "call", "debugger_wait", ToolWaitKind.UserAction).WithSession(otherSession));
            Process(machine, CopilotEvent.ForPermissionRequest(Now, "request", "shell", null).WithSession(otherSession));
            if (isReplay)
            {
                Process(machine, CopilotEvent.ForSession(CopilotEventKind.SilentResume, Now, Session2));
            }

            for (var i = 0; i < 4; i++) machine.BeginPoll();
            var confirmed = Now.AddSeconds(1);
            Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
            Process(machine, CopilotEvent.ForPermissionComplete(confirmed, "request", "approved"));
            Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(confirmed).Activity, $"Replay: {isReplay}");
            Process(machine, CopilotEvent.ForToolComplete(confirmed, "call", true));
            Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(confirmed).Activity);
            Assert.AreEqual(0, machine.QuarantinedEventCount);
        }
    }

    [TestMethod]
    public void DifferentWaitKindsAcrossSessions_RestoreLowerPriorityWaits()
    {
        var machine = new CopilotStateMachine();
        machine.BeginPoll();
        Process(machine, Start(Session1, Now));
        Process(machine, Start(Session2, Now));
        Process(machine, CopilotEvent.ForToolStart(Now, "question", "ask_question", ToolWaitKind.Answer).WithSession(Session1));
        Process(machine, CopilotEvent.ForQuestionsAsked(Now, Session1));
        Process(machine, CopilotEvent.ForToolStart(Now, "action", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session2));
        Process(machine, CopilotEvent.ForPermissionRequest(Now, "request", "shell", null).WithSession(Session1));
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now).Activity);

        for (var i = 0; i < 4; i++) machine.BeginPoll();
        var confirmed = Now.AddSeconds(1);
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot(confirmed).Activity);
        Process(machine, CopilotEvent.ForPermissionComplete(confirmed, "request", "approved"));
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(confirmed).Activity);
        Process(machine, CopilotEvent.ForAskQuestionComplete(confirmed, "question"));
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(confirmed).Activity);
        Process(machine, CopilotEvent.ForToolComplete(confirmed, "action", true));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(confirmed).Activity);
    }

    [TestMethod]
    public void Resolver_UnresolvedEnvelope_IsQuarantinedInsteadOfGuessingActiveSession()
    {
        var resolver = new CopilotAttributionResolver();
        var unresolved = _parser.ParseLine(
            EnvelopeLine("c0000001", "f0000001", "ModelCallFailureEvent (type=model.call_failure)"),
            Now);

        var result = resolver.Resolve(unresolved, new[] { Session1, Session2 });

        Assert.IsFalse(result.IsAttributed);
        StringAssert.Contains(result.Reason, "unresolved");
    }

    [TestMethod]
    public void Replay_IsIsolatedFromLiveStateAndTerminalNotifications()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);
        var diagnostics = CaptureDiagnostics(machine);

        Process(machine, Start(Session1, Now));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse("[CliBackend Information] [restore] replaying 2 persisted event(s) into the firehose.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("c1", "-", "SessionStartEvent (type=session.start)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("c2", "c1", "ToolExecutionStart toolCallId=call_replay name=ask_question"), Now.AddSeconds(3)));
        Process(machine, Parse(EnvelopeLine("c3", "c1", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(3)));
        Process(machine, Parse(EnvelopeLine("c4", "c3", "SessionIdle"), Now.AddSeconds(3)));

        Assert.AreEqual(CopilotEventPhase.Live, machine.Phase);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(4)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(4)).ActiveSessionCount);
        Assert.AreEqual(0, terminals.Count);
        Assert.AreEqual(3, machine.ReplayImportedEventCount);
        Assert.AreEqual(3, machine.HistoryImportedEventCount);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "Replay" && diagnostic.Message.StartsWith("started", StringComparison.Ordinal)));
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "Replay" && diagnostic.Message.StartsWith("ended", StringComparison.Ordinal)));

        Process(machine, SendComplete(Session1, Now.AddSeconds(5)));

        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[0].Outcome);
    }

    [TestMethod]
    public void Replay_ResolvesUnscopedCompletionsWithoutChangingLiveMappings()
    {
        var machine = new CopilotStateMachine();
        Process(machine, Start(Session1, Now));
        Process(machine, Start(Session2, Now));
        Process(machine, CopilotEvent.ForToolStart(Now, "live_call", "debugger_wait", ToolWaitKind.UserAction).WithSession(Session1));
        Process(machine, CopilotEvent.ForReplayStarted(Now, 10));
        Process(machine, CopilotEvent.ForToolStart(Now, "replay_call", "ask_question", ToolWaitKind.Answer).WithSession(Session2));
        Process(machine, CopilotEvent.ForAskQuestionComplete(Now, "replay_call"));
        Process(machine, CopilotEvent.ForPermissionRequest(Now, "replay_request", "shell", null).WithSession(Session2));
        Process(machine, CopilotEvent.ForPermissionComplete(Now, "replay_request", "approved"));

        Assert.AreEqual(4, machine.ReplayImportedEventCount);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
        Assert.AreEqual(CopilotActivity.WaitingForAction, machine.GetSnapshot(Now).Activity);
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SilentResume, Now, Session2));
        Process(machine, CopilotEvent.ForToolComplete(Now, "live_call", true));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
    }

    [TestMethod]
    public void Replay_DoesNotLetPersistedTerminalEventFinishLiveSession()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        Process(machine, Start(Session1, Now));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse("[CliBackend Information] [restore] replaying 5 persisted event(s) into the firehose.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("d1", "-", "SessionStartEvent (type=session.start)"), Now.AddSeconds(2)));
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now.AddSeconds(3), Session1));

        Assert.AreEqual(0, terminals.Count);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);

        Process(machine, Parse($"[CliBackend Information] [restore] silent resume of session {Session2}; not replaying history.", Now.AddSeconds(4)));

        Assert.AreEqual(CopilotEventPhase.Live, machine.Phase);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(4)).Activity);
        Assert.AreEqual(2, machine.HistoryImportedEventCount);

        Process(machine, SendComplete(Session1, Now.AddSeconds(5)));
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[0].Outcome);
    }

    [TestMethod]
    public void ReplayCount_CountsOnlyPersistedNonRootEnvelopeEvents()
    {
        var machine = new CopilotStateMachine();

        Process(machine, Start(Session1, Now));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse("[CliBackend Information] [restore] replaying 2 persisted event(s) into the firehose.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("r1", "-", "SessionStartEvent (type=session.start)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("r2", "r1", "SessionSkillsLoadedEvent (type=session.skills_loaded)", ephemeral: true), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("r3", "r1", "ToolExecutionStart toolCallId=call_r1 name=view"), Now.AddSeconds(3)));

        Assert.AreEqual(CopilotEventPhase.Replay, machine.Phase);

        Process(machine, Parse(EnvelopeLine("r4", "r1", "SessionSkillsLoadedEvent (type=session.skills_loaded)", ephemeral: true), Now.AddSeconds(3)));
        Assert.AreEqual(CopilotEventPhase.Replay, machine.Phase);

        Process(machine, Parse(EnvelopeLine("r5", "r1", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(4)));

        Assert.AreEqual(CopilotEventPhase.Live, machine.Phase);
        Assert.AreEqual(5, machine.HistoryImportedEventCount);
        Assert.AreEqual(5, machine.ReplayImportedEventCount);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
    }

    [TestMethod]
    public void Replay_UnattributedPersistedEventIsQuarantinedAndStillConsumesCount()
    {
        var machine = new CopilotStateMachine();
        var diagnostics = CaptureDiagnostics(machine);

        Process(machine, Parse("[CliBackend Information] [restore] replaying 1 persisted event(s) into the firehose.", Now));
        Process(machine, Parse(EnvelopeLine("u1", "unknown-root", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(1)));

        Assert.AreEqual(1, machine.QuarantinedEventCount);
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "Quarantine"));
        Assert.AreEqual(CopilotEventPhase.Live, machine.Phase);
        Assert.AreEqual(0, machine.HistoryImportedEventCount);
    }

    [TestMethod]
    public void SilentResume_EndsReplayEarly()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        Process(machine, Start(Session1, Now));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse("[CliBackend Information] [restore] replaying 10 persisted event(s) into the firehose.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("e1", "-", "SessionStartEvent (type=session.start)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("e2", "e1", "ToolExecutionStart toolCallId=call_replay name=shell"), Now.AddSeconds(2)));
        Process(machine, Parse($"[CliBackend Information] [restore] silent resume of session {Session2}; not replaying history.", Now.AddSeconds(3)));

        Assert.AreEqual(CopilotEventPhase.Live, machine.Phase);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(3)).ActiveSessionCount);

        Process(machine, Parse($"[CliBackend Information] Send start. session={Session2}, promptChars=1, chatMode=(default), conversationMode=interactive, agentMode=Interactive.", Now.AddSeconds(4)));
        Assert.AreEqual(2, machine.GetSnapshot(Now.AddSeconds(4)).ActiveSessionCount);

        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(5), Session2));

        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(5)).ActiveSessionCount);
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session2, terminals[0].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[0].Outcome);
    }

    [TestMethod]
    public void Rewind_ResetsOnlyTheRewoundSession()
    {
        var machine = new CopilotStateMachine();
        var diagnostics = CaptureDiagnostics(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        OpenSession(machine, Session2, "bbbb0001", Now.AddSeconds(1));
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SessionAborted, Now.AddSeconds(2), Session1), Now.AddSeconds(2));

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(2)).ActiveSessionCount);

        Process(machine, Parse(EnvelopeLine("a3000001", "aaaa0001", "SessionSnapshotRewindEvent (type=session.snapshot_rewind)"), Now.AddSeconds(3)));

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(3)).ActiveSessionCount);
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "Rewind" && diagnostic.Message.Contains("reset")));

        Process(machine, Parse($"[CliBackend Information] Restore truncated 11 event(s). session={Session1}, messageId=86b90b39-74a3-499a-a65e-992f7a252ed2.", Now.AddSeconds(4)));
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(5), Session2));

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(5)).Activity);

        Process(machine, Parse($"[CliBackend Information] Send start. session={Session1}, promptChars=1, chatMode=(default), conversationMode=interactive, agentMode=Interactive.", Now.AddSeconds(6)));
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(6)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(6)).ActiveSessionCount);
    }

    [TestMethod]
    public void ReloadAndSilentResume_KeepLiveSessionAndBindNewRoot()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        Process(machine, Parse($"[CliBackend Information] [reload] provider configuration changed; replacing SDK session {Session1}.", Now.AddSeconds(1)));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session1} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse($"[CliBackend Information] [restore] silent resume of session {Session1}; not replaying history.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("f1000001", "eeee0001", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("f1000002", "eeee0001", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(3)));
        Process(machine, SendComplete(Session1, Now.AddSeconds(4)));

        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(CopilotTerminalOutcome.Failed, terminals[0].Outcome);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
    }

    [TestMethod]
    public void LateIdleAfterAbort_DoesNotAffectOtherActiveSession()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        OpenSession(machine, Session2, "bbbb0001", Now.AddSeconds(1));
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SessionAborted, Now.AddSeconds(2), Session1), Now.AddSeconds(2));
        Process(machine, Parse(EnvelopeLine("a4000001", "aaaa0001", "AbortEvent (type=abort)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("a4000002", "aaaa0001", "AssistantIdleEvent (type=assistant.idle)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("a4000003", "aaaa0001", "SessionIdle"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("b4000001", "bbbb0001", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(3)));

        machine.Tick(Now.AddSeconds(6), false);

        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session1, terminals[0].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Cancelled, terminals[0].Outcome);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(6)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(6)).ActiveSessionCount);

        Process(machine, Parse(EnvelopeLine("b4000002", "bbbb0001", "AssistantIdleEvent (type=assistant.idle)"), Now.AddSeconds(7)));
        machine.Tick(Now.AddSeconds(10), false);

        Assert.AreEqual(2, terminals.Count);
        Assert.AreEqual(Session2, terminals[1].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Failed, terminals[1].Outcome);
    }

    [TestMethod]
    public void MissingSendComplete_DefaultLivenessIsTenMinutesWithoutTerminal()
    {
        var machine = new CopilotStateMachine();
        var diagnostics = CaptureDiagnostics(machine);
        var terminals = CaptureTerminals(machine);

        Process(machine, Start(Session1, Now));
        var justBeforeTimeout = Now.AddMinutes(10) - TimeSpan.FromSeconds(1);
        machine.Tick(justBeforeTimeout, false);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(justBeforeTimeout).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(justBeforeTimeout).ActiveSessionCount);

        var timeout = Now.AddMinutes(10);
        machine.Tick(timeout, false);

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(timeout).Activity);
        Assert.AreEqual(0, terminals.Count);
        Assert.IsTrue(diagnostics.Any(diagnostic =>
            diagnostic.Area == "SessionExpired" &&
            diagnostic.Message.Contains("send liveness timeout")));
    }

    [TestMethod]
    public void MissingSendComplete_ConvergesByShortLivenessWithoutTerminal()
    {
        var machine = new CopilotStateMachine(sendLivenessTimeout: TimeSpan.FromSeconds(10));
        var diagnostics = CaptureDiagnostics(machine);
        var terminals = CaptureTerminals(machine);

        Process(machine, Start(Session1, Now));
        machine.Tick(Now.AddSeconds(9), false);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(9)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(9)).ActiveSessionCount);

        machine.Tick(Now.AddSeconds(11), false);

        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(11)).Activity);
        Assert.AreEqual(0, terminals.Count);
        Assert.IsTrue(diagnostics.Any(diagnostic => diagnostic.Area == "SessionExpired"));
    }

    [TestMethod]
    public void Activity_RefreshesSendLivenessLease()
    {
        var machine = new CopilotStateMachine(sendLivenessTimeout: TimeSpan.FromSeconds(10));

        Process(machine, Start(Session1, Now));
        Process(machine, CopilotEvent.ForToolStart(Now.AddSeconds(8), "toolu_1", "shell"));
        machine.Tick(Now.AddSeconds(16), false);

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(16)).Activity);

        machine.Tick(Now.AddSeconds(19), false);
        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(19)).Activity);
    }

    [TestMethod]
    public void AssistantProgressEvents_RefreshSendLivenessLease()
    {
        var machine = new CopilotStateMachine(sendLivenessTimeout: TimeSpan.FromSeconds(10));

        Process(machine, Start(Session1, Now));
        Process(machine, Parse(
            EnvelopeLine("model1", "root1", "ModelCallStartEvent (type=model.call_start)", ephemeral: true),
            Now.AddSeconds(8)));
        Process(machine, Parse(
            EnvelopeLine("delta1", "model1", "AssistantReasoningDelta reasoningId=reasoning1 +\"progress\"", ephemeral: true),
            Now.AddSeconds(16)));

        machine.Tick(Now.AddSeconds(25), false);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(25)).Activity);

        machine.Tick(Now.AddSeconds(27), false);
        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(27)).Activity);
    }

    [TestMethod]
    public void AcknowledgeTerminal_AgeBasedClearsOnlyExpiredTerminalSessions()
    {
        var machine = new CopilotStateMachine();

        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddMilliseconds(500)), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(1), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(5), Session2), false);

        machine.AcknowledgeTerminal(Now.AddSeconds(6), TimeSpan.FromSeconds(3));
        var snapshot = machine.GetSnapshot(Now.AddSeconds(6));
        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.IsTrue(snapshot.HasUnacknowledgedTerminal);
        Assert.AreEqual(Now.AddSeconds(5), snapshot.TerminalSince);

        machine.AcknowledgeTerminal(Now.AddSeconds(9), TimeSpan.FromSeconds(3));
        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot(Now.AddSeconds(9)).Activity);
    }

    [TestMethod]
    public void TerminalOutcomes_RaisePerSessionEventsWithoutSwallowingSuccess()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        machine.Process(Start(Session1, Now), false);
        machine.Process(Start(Session2, Now.AddSeconds(1)), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(2), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now.AddSeconds(2), Session2), false);

        Assert.AreEqual(2, terminals.Count);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[0].Outcome);
        Assert.AreEqual(Session1, terminals[0].SessionId);
        Assert.AreEqual(CopilotTerminalOutcome.Failed, terminals[1].Outcome);
        Assert.AreEqual(Session2, terminals[1].SessionId);
        Assert.AreEqual(CopilotActivity.Failed, machine.GetSnapshot(Now.AddSeconds(2)).Activity);
    }

    [TestMethod]
    public void RealLogLikeSequence_IsolatesReplayRewindAndTrailingActiveSession()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "dfee61db", Now);
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(1)));
        Process(machine, Parse("[CliBackend Information] [restore] replaying 3 persisted event(s) into the firehose.", Now.AddSeconds(1)));
        Process(machine, Parse(EnvelopeLine("06394656", "-", "SessionStartEvent (type=session.start)"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("r0000001", "06394656", "ToolExecutionStart toolCallId=call_old name=view"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("r0000002", "06394656", "PermissionRequested requestId=req_old kind=read toolCallId=call_old"), Now.AddSeconds(2)));
        Process(machine, Parse(EnvelopeLine("r0000003", "06394656", "SessionIdle"), Now.AddSeconds(2)));
        Process(machine, Parse($"[CliBackend Information] [reload] provider configuration changed; replacing SDK session {Session2}.", Now.AddSeconds(3)));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session2} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(3)));
        Process(machine, Parse($"[CliBackend Information] Send start. session={Session2}, promptChars=22, chatMode=(default), conversationMode=interactive, agentMode=Interactive.", Now.AddSeconds(3)));
        Process(machine, Parse($"[CliBackend Information] [restore] silent resume of session {Session2}; not replaying history.", Now.AddSeconds(3)));

        Process(machine, Parse(EnvelopeLine("a5000001", "a829c9b3", "AssistantTurnStart turnId=0 agentId="), Now.AddSeconds(4)));
        Process(machine, Parse(EnvelopeLine("a5000002", "a5000001", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(4)));
        Process(machine, Parse(EnvelopeLine("a5000003", "a829c9b3", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(5)));
        Process(machine, Parse(EnvelopeLine("a5000004", "dfee61db", "AssistantTurnStart turnId=0 agentId="), Now.AddSeconds(5)));
        Process(machine, Parse(EnvelopeLine("a5000005", "a5000004", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(5)));
        Process(machine, Parse(EnvelopeLine("a5000006", "dfee61db", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(5)));

        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SessionAborted, Now.AddSeconds(6), Session1));
        Process(machine, Parse(EnvelopeLine("a5000007", "dfee61db", "SessionSnapshotRewindEvent (type=session.snapshot_rewind)"), Now.AddSeconds(6)));
        Process(machine, Parse($"[CliBackend Information] Restore truncated 11 event(s). session={Session1}, messageId=86b90b39-74a3-499a-a65e-992f7a252ed2.", Now.AddSeconds(6)));
        Process(machine, Parse($"[CliBackend Information] Send start. session={Session1}, promptChars=54, chatMode=(default), conversationMode=interactive, agentMode=Interactive.", Now.AddSeconds(7)));
        Process(machine, Parse($"[CliBackend Information] [reload] provider configuration changed; replacing SDK session {Session1}.", Now.AddSeconds(8)));
        Process(machine, Parse($"[CliBackend Information] [session-open] session={Session1} resuming CLI session agent='(default)' hooksConfigured=True.", Now.AddSeconds(8)));
        Process(machine, Parse($"[CliBackend Information] [restore] silent resume of session {Session1}; not replaying history.", Now.AddSeconds(8)));
        Process(machine, Parse(EnvelopeLine("d0000001", "000c8646", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(9)));
        Process(machine, Parse(EnvelopeLine("d0000002", "000c8646", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(9)));
        Process(machine, CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(10), Session1));
        Process(machine, Parse(EnvelopeLine("a5000008", "a829c9b3", "ModelCallFailureEvent (type=model.call_failure)"), Now.AddSeconds(11)));
        Process(machine, Parse(EnvelopeLine("a5000009", "a829c9b3", "AssistantTurnRetryEvent (type=assistant.turn_retry)"), Now.AddSeconds(11)));

        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot(Now.AddSeconds(11)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(11)).ActiveSessionCount);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
        Assert.AreEqual(4, machine.HistoryImportedEventCount);
        Assert.IsTrue(terminals.All(terminal => terminal.SessionId == Session1));
        Assert.AreEqual(CopilotTerminalOutcome.Cancelled, terminals[0].Outcome);
        Assert.AreEqual(CopilotTerminalOutcome.Succeeded, terminals[terminals.Count - 1].Outcome);

        machine.Tick(Now.AddMinutes(11), false);
        var snapshot = machine.GetSnapshot(Now.AddMinutes(11));
        Assert.AreEqual(CopilotActivity.Succeeded, snapshot.Activity);
        Assert.AreEqual(0, snapshot.ActiveSessionCount);
        Assert.IsTrue(terminals.All(terminal => terminal.SessionId == Session1));
    }

    [TestMethod]
    public void AskUserQuestion_IsAttributedToItsOwnSessionThroughParentChain()
    {
        var machine = new CopilotStateMachine();
        var terminals = CaptureTerminals(machine);

        OpenSession(machine, Session1, "aaaa0001", Now);
        OpenSession(machine, Session2, "bbbb0001", Now.AddSeconds(1));

        ProcessEnvelope(machine, "a1000001", "aaaa0001", "ToolExecutionStart toolCallId=call_askuser name=ask_user args=\"{}\"", Now.AddSeconds(2));
        ProcessEnvelope(machine, "a1000002", "a1000001", "HookStartEvent (type=hook.start)", Now.AddSeconds(2));
        ProcessEnvelope(machine, "a1000003", "a1000002", "HookEndEvent (type=hook.end)", Now.AddSeconds(2));
        Process(machine, Parse(EnvelopeLine("a1000004", "a1000003", "UserInputRequestedEvent (type=user_input.requested)", ephemeral: true), Now.AddSeconds(2)));

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(2)).Activity);

        Process(machine, SendComplete(Session2, Now.AddSeconds(3)));

        Assert.AreEqual(CopilotActivity.WaitingForAnswer, machine.GetSnapshot(Now.AddSeconds(3)).Activity);
        Assert.AreEqual(1, machine.GetSnapshot(Now.AddSeconds(3)).ActiveSessionCount);
        Assert.AreEqual(Session2, terminals[0].SessionId);

        ProcessEnvelope(machine, "a1000005", "a1000003", "ToolExecutionComplete toolCallId=call_askuser success=True", Now.AddSeconds(4));
        Process(machine, SendComplete(Session1, Now.AddSeconds(5)));

        Assert.AreEqual(CopilotActivity.Succeeded, machine.GetSnapshot(Now.AddSeconds(5)).Activity);
        Assert.AreEqual(0, machine.GetSnapshot(Now.AddSeconds(5)).ActiveSessionCount);
        Assert.AreEqual(0, machine.QuarantinedEventCount);
        Assert.AreEqual(2, terminals.Count);
        Assert.AreEqual(Session1, terminals[1].SessionId);
    }

    private static CopilotEvent Start(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendStarted, timestamp, sessionId);

    private static CopilotEvent SendComplete(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendCompleted, timestamp, sessionId);

    private static string EnvelopeLine(string eventId, string parentId, string body, bool ephemeral = false)
        => $"[CliBackend Information] << [id={eventId} parent={parentId} agent=-{(ephemeral ? " ephemeral" : string.Empty)}] {body}";

    private CopilotEvent Parse(string line)
    {
        var result = _parser.ParseLine(line, Now);
        Assert.IsNotNull(result, line);
        return result;
    }

    private CopilotEvent Parse(string line, DateTimeOffset timestamp)
    {
        var result = _parser.ParseLine(line, timestamp);
        Assert.IsNotNull(result, line);
        return result;
    }

    private void OpenSession(
        CopilotStateMachine machine,
        string sessionId,
        string rootId,
        DateTimeOffset timestamp)
    {
        Process(machine, Parse($"[CliBackend Information] [session-open] session={sessionId} creating CLI session agent='(default)' hooksConfigured=True."));
        Process(machine, CopilotEventParser_Parse(EnvelopeLine(rootId, "-", "SessionStartEvent (type=session.start)"), timestamp));
        Process(machine, CopilotEventParser_Parse($"[CliBackend Information] Send start. session={sessionId}, promptChars=1, chatMode=(default), conversationMode=interactive, agentMode=Interactive.", timestamp));
    }

    private void ProcessEnvelope(
        CopilotStateMachine machine,
        string eventId,
        string parentId,
        string body,
        DateTimeOffset timestamp)
    {
        Process(machine, CopilotEventParser_Parse(EnvelopeLine(eventId, parentId, body), timestamp));
    }

    private CopilotEvent CopilotEventParser_Parse(string line, DateTimeOffset timestamp)
    {
        var result = _parser.ParseLine(line, timestamp);
        Assert.IsNotNull(result, line);
        return result;
    }

    private static void Process(CopilotStateMachine machine, CopilotEvent copilotEvent)
    {
        machine.Process(copilotEvent, false);
    }

    private static void Process(CopilotStateMachine machine, CopilotEvent copilotEvent, DateTimeOffset timestamp)
    {
        machine.Process(copilotEvent, false);
    }

    private static List<CopilotTerminalEventArgs> CaptureTerminals(CopilotStateMachine machine)
    {
        var terminals = new List<CopilotTerminalEventArgs>();
        machine.TerminalReached += (_, args) => terminals.Add(args);
        return terminals;
    }

    private static List<CopilotDiagnosticEventArgs> CaptureDiagnostics(CopilotStateMachine machine)
    {
        var diagnostics = new List<CopilotDiagnosticEventArgs>();
        machine.Diagnostic += (_, args) => diagnostics.Add(args);
        return diagnostics;
    }
}
