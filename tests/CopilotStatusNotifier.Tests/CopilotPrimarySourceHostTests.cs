using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotPrimarySourceHostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";

    [TestMethod]
    public void Start_DefaultsToOutputAndStartsOnlyOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);

        var generation = host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(output.Generation, generation);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(0, harness.StartCount);
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void Start_WithHarnessOptInStartsOnlyHarness()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);

        var generation = host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Harness, host.ActiveSource);
        Assert.AreEqual(harness.Generation, generation);
        Assert.AreEqual(0, output.StartCount);
        Assert.AreEqual(1, harness.StartCount);
    }

    [TestMethod]
    public void Start_WhenHarnessIsMissingFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness: null,
            CopilotPrimarySourceKind.Harness);

        host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(1, output.StartCount);
    }

    [TestMethod]
    public void SetHarnessCoordinator_AllowsLaterSwitchToHarness()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness: null,
            CopilotPrimarySourceKind.Output);
        host.Start();
        host.CompleteRebuild();

        host.SetHarnessCoordinator(harness);
        host.SwitchTo(CopilotPrimarySourceKind.Harness, "setting-changed");

        Assert.AreEqual(CopilotPrimarySourceKind.Harness, host.ActiveSource);
        Assert.AreEqual(1, output.StopCount);
        Assert.AreEqual(1, harness.StartCount);
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void Start_WhenHarnessStartFailsFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator { StartException = new InvalidOperationException("boom") };
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);

        var generation = host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(output.Generation, generation);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        StringAssert.Contains(changes[0].Reason, "harness-start-failed-fallback");
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void Start_WhenHarnessReportsUnavailableSynchronouslyFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator
        {
            StatusOnStart = CopilotSourceStatus.Unavailable,
        };
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);

        var generation = host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(output.Generation, generation);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        Assert.AreEqual("harness-unavailable-fallback", changes[0].Reason);
        Assert.IsTrue(host.IsRunning);
    }

    [TestMethod]
    public void Start_WhenHarnessReportsUnavailableThenThrowsStillFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator
        {
            StatusOnStart = CopilotSourceStatus.Unavailable,
            StartException = new InvalidOperationException("boom"),
        };
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);

        var generation = host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(output.Generation, generation);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        StringAssert.Contains(changes[0].Reason, "harness-start-failed-fallback");
        Assert.IsTrue(host.IsRunning);
    }

    [TestMethod]
    public void Start_WhenHarnessStartAndStopFailStillFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator
        {
            StartException = new InvalidOperationException("start boom"),
            StopException = new InvalidOperationException("stop boom"),
        };
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);

        host.Start();

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
    }

    [TestMethod]
    public void HarnessUnavailable_FallsBackToOutputAndRaisesChange()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);
        host.Start();
        host.CompleteRebuild();

        harness.EmitStatus(harness.Generation, CopilotSourceStatus.Unavailable);

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual("harness-unavailable-fallback", changes[0].Reason);
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void SwitchToOutput_StopsHarnessStartsOutputAndMarksRebuild()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);
        host.Start();
        host.CompleteRebuild();

        host.SwitchTo(CopilotPrimarySourceKind.Output, "manual");

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        Assert.AreEqual("manual", changes[0].Reason);
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void SwitchToHarness_WhenHarnessStartFailsFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);
        host.Start();
        host.CompleteRebuild();
        harness.StartException = new InvalidOperationException("boom");

        host.SwitchTo(CopilotPrimarySourceKind.Harness, "manual");

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(2, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        StringAssert.Contains(changes[0].Reason, "manual:harness-start-failed-fallback");
        Assert.IsTrue(host.IsRebuildPending);
    }

    [TestMethod]
    public void SwitchToHarness_WhenHarnessReportsUnavailableSynchronouslyFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);
        host.Start();
        host.CompleteRebuild();
        harness.StatusOnStart = CopilotSourceStatus.Unavailable;

        host.SwitchTo(CopilotPrimarySourceKind.Harness, "manual");

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(2, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(2, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Current);
        Assert.AreEqual("manual", changes[0].Reason);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[1].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[1].Current);
        Assert.AreEqual("harness-unavailable-fallback", changes[1].Reason);
        Assert.IsTrue(host.IsRunning);
    }

    [TestMethod]
    public void SwitchToHarness_WhenHarnessReportsUnavailableThenThrowsStillFallsBackToOutput()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);
        var changes = new List<CopilotPrimarySourceChangedEventArgs>();
        host.ActiveSourceChanged += (_, e) => changes.Add(e);
        host.Start();
        host.CompleteRebuild();
        harness.StatusOnStart = CopilotSourceStatus.Unavailable;
        harness.StartException = new InvalidOperationException("boom");

        host.SwitchTo(CopilotPrimarySourceKind.Harness, "manual");

        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
        Assert.AreEqual(2, output.StartCount);
        Assert.AreEqual(1, harness.StopCount);
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, changes[0].Previous);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, changes[0].Current);
        StringAssert.Contains(changes[0].Reason, "manual:harness-start-failed-fallback");
        Assert.IsTrue(host.IsRunning);
    }

    [TestMethod]
    public void SwitchToSameSource_DoesNothing()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);
        var changeCount = 0;
        host.ActiveSourceChanged += (_, _) => changeCount++;
        host.Start();

        host.SwitchTo(CopilotPrimarySourceKind.Output, "manual");

        Assert.AreEqual(0, changeCount);
        Assert.AreEqual(1, output.StartCount);
        Assert.AreEqual(0, output.StopCount);
    }

    [TestMethod]
    public void InactiveCoordinatorEventsAndStatuses_AreIgnored()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Output);
        var transitions = new List<CopilotSourceTransitionEventArgs>();
        var statuses = new List<CopilotSourceStatusEventArgs>();
        host.TransitionReceived += (_, e) => transitions.Add(e);
        host.StatusChanged += (_, e) => statuses.Add(e);
        host.Start();

        harness.EmitTransition(harness.Generation, CreateTransition());
        harness.EmitStatus(harness.Generation, CopilotSourceStatus.Unavailable);

        Assert.AreEqual(0, transitions.Count);
        Assert.AreEqual(0, statuses.Count);
        Assert.AreEqual(CopilotPrimarySourceKind.Output, host.ActiveSource);
    }

    [TestMethod]
    public void EventsAfterStop_AreIgnored()
    {
        var output = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness: null,
            CopilotPrimarySourceKind.Output);
        var transitions = new List<CopilotSourceTransitionEventArgs>();
        var statuses = new List<CopilotSourceStatusEventArgs>();
        host.TransitionReceived += (_, e) => transitions.Add(e);
        host.StatusChanged += (_, e) => statuses.Add(e);
        host.Start();
        host.Stop();

        output.EmitTransition(output.Generation, CreateTransition());
        output.EmitStatus(output.Generation, CopilotSourceStatus.Reset);

        Assert.AreEqual(0, transitions.Count);
        Assert.AreEqual(0, statuses.Count);
        Assert.IsFalse(host.IsRebuildPending);
    }

    [TestMethod]
    public void ActiveStatusReset_MarksRebuildPending()
    {
        var output = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness: null,
            CopilotPrimarySourceKind.Output);
        host.Start();
        host.CompleteRebuild();

        output.EmitStatus(output.Generation, CopilotSourceStatus.Reset);

        Assert.IsTrue(host.IsRebuildPending);
        host.CompleteRebuild();
        Assert.IsFalse(host.IsRebuildPending);
    }

    [TestMethod]
    public void PollTickSnapshotAndAcknowledge_DelegateToActiveCoordinatorOnly()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        using var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        host.Start();
        var tick = new CopilotStateCoreTick(Now, isForeground: true);

        host.Poll(isForeground: true);
        var transition = host.Tick(tick);
        var snapshot = host.GetSnapshot(Now);
        host.AcknowledgeTerminal(Now, TimeSpan.FromSeconds(1));

        Assert.AreSame(harness.TransitionToReturn, transition);
        Assert.AreSame(harness.Snapshot, snapshot);
        Assert.AreEqual(1, harness.PollCount);
        Assert.AreEqual(1, harness.TickCount);
        Assert.AreEqual(tick, harness.LastTick);
        Assert.AreEqual(1, harness.AcknowledgeCount);
        Assert.AreEqual(0, output.PollCount);
        Assert.AreEqual(0, output.TickCount);
        Assert.AreEqual(0, output.AcknowledgeCount);
    }

    [TestMethod]
    public void Dispose_UnsubscribesAndDisposesBothCoordinators()
    {
        var output = new FakeCoordinator();
        var harness = new FakeCoordinator();
        var host = new CopilotPrimarySourceHost(
            output,
            harness,
            CopilotPrimarySourceKind.Harness);
        host.Start();

        host.Dispose();
        host.Dispose();

        Assert.AreEqual(1, output.DisposeCount);
        Assert.AreEqual(1, harness.DisposeCount);
        Assert.IsFalse(output.HasSubscribers);
        Assert.IsFalse(harness.HasSubscribers);
        Assert.ThrowsException<ObjectDisposedException>(() => host.Start());
    }

    private static CopilotStateCoreTransition CreateTransition()
    {
        var snapshot = new CopilotStatusNotifierSnapshot(CopilotActivity.Busy, 1, false, null);
        return new CopilotStateCoreTransition(snapshot, Array.Empty<CopilotStateCoreOutput>());
    }

    private sealed class FakeCoordinator : ICopilotSourceCoordinator
    {
        private long _generation;

        public FakeCoordinator()
        {
            Snapshot = new CopilotStatusNotifierSnapshot(CopilotActivity.Idle, 0, false, null);
            TransitionToReturn = new CopilotStateCoreTransition(
                Snapshot,
                Array.Empty<CopilotStateCoreOutput>());
        }

        public event EventHandler<CopilotSourceTransitionEventArgs> TransitionReceived;
        public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

        public CopilotSourceRole Role { get; set; } = CopilotSourceRole.Primary;
        public CopilotSourceHealth Health { get; set; } = CopilotSourceHealth.Unknown;
        public long Generation => _generation;
        public bool IsRunning { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int PollCount { get; private set; }
        public int TickCount { get; private set; }
        public int AcknowledgeCount { get; private set; }
        public int DisposeCount { get; private set; }
        public CopilotStateCoreTick LastTick { get; private set; }
        public Exception StartException { get; set; }
        public Exception StopException { get; set; }
        public CopilotSourceStatus? StatusOnStart { get; set; }
        public CopilotStatusNotifierSnapshot Snapshot { get; set; }
        public CopilotStateCoreTransition TransitionToReturn { get; set; }

        public bool HasSubscribers =>
            TransitionReceived != null || StatusChanged != null;

        public long Start()
        {
            StartCount++;
            _generation++;
            IsRunning = true;
            if (StatusOnStart.HasValue)
            {
                EmitStatus(_generation, StatusOnStart.Value);
            }

            if (StartException != null)
            {
                throw StartException;
            }

            return _generation;
        }

        public void Poll(bool isForeground)
        {
            PollCount++;
        }

        public CopilotStateCoreTransition Tick(CopilotStateCoreTick input)
        {
            TickCount++;
            LastTick = input;
            return TransitionToReturn;
        }

        public CopilotStatusNotifierSnapshot GetSnapshot(DateTimeOffset now)
        {
            return Snapshot;
        }

        public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
        {
            AcknowledgeCount++;
        }

        public void Stop()
        {
            StopCount++;
            IsRunning = false;
            if (StopException != null)
            {
                throw StopException;
            }
        }

        public void Dispose()
        {
            DisposeCount++;
            TransitionReceived = null;
            StatusChanged = null;
        }

        public void EmitTransition(long generation, CopilotStateCoreTransition transition)
        {
            TransitionReceived?.Invoke(
                this,
                new CopilotSourceTransitionEventArgs(
                    generation,
                    CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1),
                    transition));
        }

        public void EmitStatus(long generation, CopilotSourceStatus status)
        {
            StatusChanged?.Invoke(this, new CopilotSourceStatusEventArgs(generation, status));
        }
    }
}