using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotStateCoreParityTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void FixedEventSequence_MatchesLegacySnapshotsAndOrderedTransitions()
    {
        using var harness = new ParityHarness();

        harness.BeginPoll(Now);
        harness.Process(
            CopilotEvent.ForSession(CopilotEventKind.SessionOpened, Now, Session1),
            false,
            Now);
        harness.Process(CopilotEvent.ForReplayStarted(Now.AddSeconds(1), 1), false, Now.AddSeconds(1));

        var replayEvent = CopilotEvent.ForSession(
            CopilotEventKind.ModelCallFailed,
            Now.AddSeconds(2),
            Session1);
        replayEvent.AttachEnvelope("replay-event", "-", "ModelCallFailureEvent", isEphemeral: false);
        harness.Process(replayEvent, false, Now.AddSeconds(2));
        Assert.AreEqual(1, harness.Core.HistoryImportedEventCount);
        Assert.AreEqual(CopilotActivity.Idle, harness.Core.GetSnapshot(Now.AddSeconds(2)).Activity);

        harness.Process(Start(Session1, Now.AddSeconds(3)), true, Now.AddSeconds(3));
        harness.Process(
            CopilotEvent.ForToolStart(Now.AddSeconds(4), "toolu_1", "ask_question"),
            true,
            Now.AddSeconds(4));
        harness.Process(
            CopilotEvent.ForQuestionsAsked(Now.AddSeconds(5), Session1),
            true,
            Now.AddSeconds(5));
        harness.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(6), "req_1", "shell", "toolu_1"),
            true,
            Now.AddSeconds(6));
        harness.BeginPoll(Now.AddSeconds(6.1));
        harness.BeginPoll(Now.AddSeconds(6.2));
        harness.BeginPoll(Now.AddSeconds(6.3));
        harness.BeginPoll(Now.AddSeconds(6.4));
        harness.AssertSnapshot(Now.AddSeconds(7), CopilotActivity.WaitingForPermission);

        harness.Process(
            CopilotEvent.ForPermissionComplete(Now.AddSeconds(7), "req_1", "approved"),
            true,
            Now.AddSeconds(7));
        harness.Process(
            CopilotEvent.ForAskQuestionComplete(Now.AddSeconds(8), "toolu_1"),
            true,
            Now.AddSeconds(8));
        harness.Process(
            CopilotEvent.ForToolComplete(Now.AddSeconds(9), "toolu_1", success: true),
            true,
            Now.AddSeconds(9));
        harness.Process(
            CopilotEvent.ForSession(CopilotEventKind.ModelCallFailed, Now.AddSeconds(10), Session1),
            false,
            Now.AddSeconds(10));
        harness.Process(
            CopilotEvent.ForSession(CopilotEventKind.SessionIdle, Now.AddSeconds(11), Session1),
            false,
            Now.AddSeconds(11));
        harness.Tick(Now.AddSeconds(12), false);
        harness.Tick(Now.AddSeconds(13), false);
        harness.AssertSnapshot(Now.AddSeconds(13), CopilotActivity.Failed);

        harness.AcknowledgeTerminal(Now.AddSeconds(14), TimeSpan.FromSeconds(1));
        harness.AssertSnapshot(Now.AddSeconds(14), CopilotActivity.Idle);

        // Two active sessions must retain independent terminal transitions. The
        // unattributed activity is quarantined rather than applied to both.
        harness.Process(Start(Session1, Now.AddSeconds(15)), false, Now.AddSeconds(15));
        harness.Process(Start(Session2, Now.AddSeconds(16)), false, Now.AddSeconds(16));
        harness.Process(
            CopilotEvent.Simple(CopilotEventKind.ActivityObserved, Now.AddSeconds(16.5)),
            false,
            Now.AddSeconds(16.5));
        Assert.AreEqual(1, harness.Core.QuarantinedEventCount);
        harness.Process(Complete(Session1, Now.AddSeconds(17)), false, Now.AddSeconds(17));
        harness.Process(
            CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now.AddSeconds(18), Session2),
            false,
            Now.AddSeconds(18));
        harness.AssertSnapshot(Now.AddSeconds(18), CopilotActivity.Failed);

        // A new send removes old terminal projections and permits the same
        // session ID to produce a later, independent terminal transition.
        harness.Process(Start(Session1, Now.AddSeconds(19)), true, Now.AddSeconds(19));
        harness.Process(Complete(Session1, Now.AddSeconds(20)), true, Now.AddSeconds(20));
        harness.AssertSnapshot(Now.AddSeconds(20), CopilotActivity.Succeeded);

        harness.Process(Start(Session1, Now.AddSeconds(21)), false, Now.AddSeconds(21));
        harness.Process(
            CopilotEvent.ForSession(CopilotEventKind.SessionIdle, Now.AddSeconds(22), Session1),
            false,
            Now.AddSeconds(22));
        harness.Tick(Now.AddSeconds(28), false);
        harness.AssertSnapshot(Now.AddSeconds(28), CopilotActivity.Idle);

        harness.Reset(Now.AddSeconds(29));
        harness.AssertSnapshot(Now.AddSeconds(29), CopilotActivity.Idle);
        Assert.AreEqual(0, harness.Core.QuarantinedEventCount);
        Assert.AreEqual(0, harness.Core.HistoryImportedEventCount);
    }

    [TestMethod]
    public void UserActionWait_PassesThroughStateCoreAdapter()
    {
        using var harness = new ParityHarness();

        harness.Process(Start(Session1, Now), true, Now);
        harness.Process(
            CopilotEvent.ForToolStart(
                Now.AddSeconds(1),
                "toolu_wait",
                "debugger_wait",
                isUserActionWait: true),
            true,
            Now.AddSeconds(1));
        harness.AssertSnapshot(Now.AddSeconds(1), CopilotActivity.WaitingForAction);

        harness.Process(
            CopilotEvent.ForToolComplete(Now.AddSeconds(2), "toolu_wait", success: true),
            true,
            Now.AddSeconds(2));
        harness.AssertSnapshot(Now.AddSeconds(2), CopilotActivity.Busy);
    }

    [TestMethod]
    public void EventAdapter_RoundTripsSourceAndAttributionMetadata()
    {
        var input = new CopilotStateCoreEvent(
            CopilotEventKind.PermissionRequested,
            Now,
            isForeground: true,
            sessionId: Session1,
            toolCallId: "toolu_1",
            toolName: "shell",
            requestId: "req_1",
            permissionKind: "shell",
            result: "pending",
            success: false,
            count: 3,
            boundaryId: "boundary_1",
            eventId: "event_1",
            parentId: "parent_1",
            eventName: "PermissionRequestedEvent",
            isEphemeral: true,
            isUserActionWait: true,
            origin: CopilotEventOrigin.Replay);

        var legacy = CopilotStateCoreEventAdapter.ToCopilotEvent(input);
        var roundTrip = CopilotStateCoreEventAdapter.FromCopilotEvent(legacy, input.IsForeground);

        Assert.AreEqual(input.Kind, roundTrip.Kind);
        Assert.AreEqual(input.Timestamp, roundTrip.Timestamp);
        Assert.AreEqual(input.IsForeground, roundTrip.IsForeground);
        Assert.AreEqual(input.SessionId, roundTrip.SessionId);
        Assert.AreEqual(input.ToolCallId, roundTrip.ToolCallId);
        Assert.AreEqual(input.ToolName, roundTrip.ToolName);
        Assert.AreEqual(input.RequestId, roundTrip.RequestId);
        Assert.AreEqual(input.PermissionKind, roundTrip.PermissionKind);
        Assert.AreEqual(input.Result, roundTrip.Result);
        Assert.AreEqual(input.Success, roundTrip.Success);
        Assert.AreEqual(input.Count, roundTrip.Count);
        Assert.AreEqual(input.BoundaryId, roundTrip.BoundaryId);
        Assert.AreEqual(input.EventId, roundTrip.EventId);
        Assert.AreEqual(input.ParentId, roundTrip.ParentId);
        Assert.AreEqual(input.EventName, roundTrip.EventName);
        Assert.AreEqual(input.IsEphemeral, roundTrip.IsEphemeral);
        Assert.AreEqual(input.IsUserActionWait, roundTrip.IsUserActionWait);
        Assert.AreEqual(input.Origin, roundTrip.Origin);
        Assert.IsTrue(roundTrip.HasEnvelope);
    }

    private static CopilotEvent Start(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendStarted, timestamp, sessionId);

    private static CopilotEvent Complete(string sessionId, DateTimeOffset timestamp)
        => CopilotEvent.ForSession(CopilotEventKind.SendCompleted, timestamp, sessionId);

    private sealed class ParityHarness : IDisposable
    {
        private readonly FakeCopilotClock _clock = new(Now);
        private readonly CopilotStateMachine _legacy;
        private readonly List<CopilotStateCoreOutput> _legacyOutputs = new();

        public ParityHarness()
        {
            _legacy = new CopilotStateMachine(clock: _clock);
            _legacy.TerminalReached += (_, e) => _legacyOutputs.Add(CopilotStateCoreOutput.ForTerminal(e));
            _legacy.Diagnostic += (_, e) => _legacyOutputs.Add(CopilotStateCoreOutput.ForDiagnostic(e));
            Core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: _clock), _clock);
        }

        public CopilotStateCoreAdapter Core { get; }

        public void BeginPoll(DateTimeOffset now)
        {
            _clock.Now = now;
            _legacy.BeginPoll();
            Core.BeginPoll();
            AssertDiagnostics();
        }

        public void Process(CopilotEvent input, bool isForeground, DateTimeOffset now)
        {
            _clock.Now = now;
            _legacyOutputs.Clear();
            _legacy.Process(input, isForeground);
            var expected = _legacy.GetSnapshot(now);
            var actual = Core.Process(CopilotStateCoreEventAdapter.FromCopilotEvent(input, isForeground));
            AssertSnapshot(expected, actual.Snapshot);
            AssertOutputs(_legacyOutputs, actual.Outputs);
            AssertDiagnostics();
        }

        public void Tick(DateTimeOffset now, bool isForeground)
        {
            _clock.Now = now;
            _legacyOutputs.Clear();
            _legacy.Tick(now, isForeground);
            var expected = _legacy.GetSnapshot(now);
            var actual = Core.Tick(new CopilotStateCoreTick(now, isForeground));
            AssertSnapshot(expected, actual.Snapshot);
            AssertOutputs(_legacyOutputs, actual.Outputs);
            AssertDiagnostics();
        }

        public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
        {
            _clock.Now = now;
            _legacy.AcknowledgeTerminal(now, minimumAge);
            Core.AcknowledgeTerminal(now, minimumAge);
            AssertSnapshot(_legacy.GetSnapshot(now), Core.GetSnapshot(now));
        }

        public void AssertSnapshot(DateTimeOffset now, CopilotActivity expectedActivity)
        {
            _clock.Now = now;
            var expected = _legacy.GetSnapshot(now);
            var actual = Core.GetSnapshot(now);
            AssertSnapshot(expected, actual);
            Assert.AreEqual(expectedActivity, actual.Activity);
        }

        public void Reset(DateTimeOffset now)
        {
            _clock.Now = now;
            _legacyOutputs.Clear();
            _legacy.Reset();
            Core.Reset();
            AssertSnapshot(_legacy.GetSnapshot(now), Core.GetSnapshot(now));
            AssertOutputs(_legacyOutputs, Array.Empty<CopilotStateCoreOutput>());
            AssertDiagnostics();
        }

        public void Dispose()
            => Core.Dispose();

        private void AssertDiagnostics()
        {
            Assert.AreEqual(_legacy.Phase, Core.Phase);
            Assert.AreEqual(_legacy.QuarantinedEventCount, Core.QuarantinedEventCount);
            Assert.AreEqual(_legacy.HistoryImportedEventCount, Core.HistoryImportedEventCount);
            Assert.AreEqual(_legacy.ReplayImportedEventCount, Core.ReplayImportedEventCount);
        }

        private static void AssertSnapshot(
            CopilotStatusNotifierSnapshot expected,
            CopilotStatusNotifierSnapshot actual)
        {
            Assert.AreEqual(expected.Activity, actual.Activity);
            Assert.AreEqual(expected.ActiveSessionCount, actual.ActiveSessionCount);
            Assert.AreEqual(expected.HasUnacknowledgedTerminal, actual.HasUnacknowledgedTerminal);
            Assert.AreEqual(expected.TerminalSince, actual.TerminalSince);
        }

        private static void AssertOutputs(
            IReadOnlyList<CopilotStateCoreOutput> expected,
            IReadOnlyList<CopilotStateCoreOutput> actual)
        {
            Assert.AreEqual(expected.Count, actual.Count);
            for (var index = 0; index < expected.Count; index++)
            {
                Assert.AreEqual(expected[index].Kind, actual[index].Kind, $"output {index}");
                if (expected[index].Kind == CopilotStateCoreOutputKind.Diagnostic)
                {
                    Assert.AreEqual(expected[index].Diagnostic.Area, actual[index].Diagnostic.Area);
                    Assert.AreEqual(expected[index].Diagnostic.Message, actual[index].Diagnostic.Message);
                }
                else
                {
                    Assert.AreEqual(expected[index].Terminal.Outcome, actual[index].Terminal.Outcome);
                    Assert.AreEqual(expected[index].Terminal.SessionId, actual[index].Terminal.SessionId);
                    Assert.AreEqual(expected[index].Terminal.IsForeground, actual[index].Terminal.IsForeground);
                }
            }
        }
    }

    private sealed class FakeCopilotClock : ICopilotClock
    {
        public FakeCopilotClock(DateTimeOffset now)
        {
            Now = now;
        }

        public DateTimeOffset Now { get; set; }
    }
}
