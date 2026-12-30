using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotSourceCoordinatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void StartStopRestart_RejectsStaleEventsAndStatusesBeforeStateProcessing()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var transitions = new List<CopilotSourceTransitionEventArgs>();
        var statuses = new List<CopilotSourceStatusEventArgs>();
        coordinator.TransitionReceived += (_, e) => transitions.Add(e);
        coordinator.StatusChanged += (_, e) => statuses.Add(e);

        var firstGeneration = coordinator.Start();
        Assert.AreEqual(firstGeneration, coordinator.Start());
        Assert.AreEqual(1, adapter.StartCount);

        adapter.Emit(firstGeneration, Start(Session1));
        Assert.AreEqual(1, transitions.Count);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);

        coordinator.Stop();
        coordinator.Stop();
        Assert.AreEqual(1, adapter.StopCount);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);

        var secondGeneration = coordinator.Start();
        Assert.AreNotEqual(firstGeneration, secondGeneration);
        adapter.Emit(firstGeneration, CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now, Session1));
        adapter.EmitStatus(firstGeneration, CopilotSourceStatus.Unavailable);

        Assert.AreEqual(0, adapter.ProcessStatusCount);
        Assert.AreEqual(1, transitions.Count);
        Assert.AreEqual(0, statuses.Count);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);

        adapter.Emit(secondGeneration, Start(Session2));
        Assert.AreEqual(2, transitions.Count);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void Dispose_UnsubscribesAndReleasesSourceResources()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        var coordinator = new CopilotSourceCoordinator(adapter, core);
        var statusCount = 0;
        coordinator.StatusChanged += (_, _) => statusCount++;
        var generation = coordinator.Start();

        coordinator.Dispose();
        coordinator.Dispose();
        coordinator.Stop();
        coordinator.Poll(isForeground: false);
        adapter.EmitStatus(generation, CopilotSourceStatus.Available);

        Assert.IsFalse(coordinator.IsRunning);
        Assert.AreEqual(1, adapter.StopCount);
        Assert.AreEqual(1, adapter.DisposeCount);
        Assert.AreEqual(0, adapter.PollCount);
        Assert.AreEqual(0, statusCount);
        Assert.IsFalse(adapter.HasSubscribers);
        Assert.ThrowsException<ObjectDisposedException>(() => coordinator.Start());
    }

    [TestMethod]
    public void TransitionSubscriberException_DoesNotSkipLaterEventsInSameBatch()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        var log = new CopilotStatusNotifierLog();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core, log: log);
        var transitionCount = 0;
        var terminals = new List<CopilotTerminalEventArgs>();
        coordinator.TransitionReceived += (_, e) =>
        {
            transitionCount++;
            if (transitionCount == 1)
            {
                throw new InvalidOperationException("Transition subscriber failed.");
            }

            terminals.AddRange(e.Transition.Outputs
                .Where(output => output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                .Select(output => output.Terminal));
        };
        var generation = coordinator.Start();

        adapter.EmitBatch(
            generation,
            Start(Session1),
            CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now, Session1));

        Assert.AreEqual(2, transitionCount);
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session1, terminals[0].SessionId);
        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot source transition dispatch", log.Errors[0].Area);
    }

    [TestMethod]
    public void TransitionSubscriberRestart_DoesNotPublishStaleTransitionToLaterSubscribers()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var restart = true;
        var laterGenerations = new List<long>();
        coordinator.TransitionReceived += (_, _) =>
        {
            if (restart)
            {
                restart = false;
                coordinator.Stop();
                coordinator.Start();
            }
        };
        coordinator.TransitionReceived += (_, e) => laterGenerations.Add(e.Generation);
        var firstGeneration = coordinator.Start();

        adapter.Emit(firstGeneration, Start(Session1));

        Assert.AreEqual(0, laterGenerations.Count);
        Assert.AreEqual(2, adapter.StartCount);

        var secondGeneration = coordinator.Generation;
        adapter.Emit(secondGeneration, Start(Session2));

        CollectionAssert.AreEqual(new[] { secondGeneration }, laterGenerations.ToArray());
    }

    [TestMethod]
    public void StatusSubscriberRestart_DoesNotPublishStaleStatusToLaterSubscribers()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var restart = true;
        var laterGenerations = new List<long>();
        coordinator.StatusChanged += (_, _) =>
        {
            if (restart)
            {
                restart = false;
                coordinator.Stop();
                coordinator.Start();
            }
        };
        coordinator.StatusChanged += (_, e) => laterGenerations.Add(e.Generation);
        var firstGeneration = coordinator.Start();

        adapter.EmitStatus(firstGeneration, CopilotSourceStatus.Available);

        Assert.AreEqual(0, laterGenerations.Count);
        Assert.AreEqual(2, adapter.StartCount);

        var secondGeneration = coordinator.Generation;
        adapter.EmitStatus(secondGeneration, CopilotSourceStatus.Available);

        CollectionAssert.AreEqual(new[] { secondGeneration }, laterGenerations.ToArray());
    }

    [TestMethod]
    public void ShadowSource_DoesNotProcessOrPublishLiveTransitions()
    {
        var adapter = new FakeSourceAdapter();
        var clock = new FakeClock();
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core, CopilotSourceRole.Shadow);
        var transitionCount = 0;
        var statusCount = 0;
        var shadowBatches = new List<CopilotSourceEventsEventArgs>();
        coordinator.TransitionReceived += (_, _) => transitionCount++;
        coordinator.StatusChanged += (_, _) => statusCount++;
        coordinator.ShadowEventsReceived += (_, e) => shadowBatches.Add(e);
        var generation = coordinator.Start();

        adapter.Emit(generation, Start(Session1));
        adapter.Emit(generation, CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now, Session1));
        adapter.EmitStatus(generation, CopilotSourceStatus.Available);

        Assert.AreEqual(0, transitionCount);
        Assert.AreEqual(2, shadowBatches.Count);
        Assert.AreEqual(generation, shadowBatches[0].Generation);
        Assert.AreEqual(CopilotEventKind.SendStarted, shadowBatches[0].Events.Single().Kind);
        Assert.AreEqual(CopilotEventKind.SendFailed, shadowBatches[1].Events.Single().Kind);
        Assert.AreEqual(1, statusCount);
        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
    }

    private static CopilotEvent Start(string sessionId)
        => CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, sessionId);

    private sealed class FakeSourceAdapter : ICopilotSourceAdapter
    {
        private long _generation;

        public event EventHandler<CopilotSourceEventsEventArgs> EventsReceived;
        public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

        public CopilotSourceHealth Health { get; private set; } = CopilotSourceHealth.Unknown;
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int PollCount { get; private set; }
        public int ProcessStatusCount { get; private set; }
        public bool HasSubscribers => EventsReceived != null || StatusChanged != null;

        public void Start(long generation)
        {
            _generation = generation;
            StartCount++;
            Health = CopilotSourceHealth.Unknown;
        }

        public void Poll(bool isForeground)
        {
            PollCount++;
        }

        public bool ProcessStatus(long generation, CopilotSourceStatus status)
        {
            if (generation != _generation)
            {
                return false;
            }

            ProcessStatusCount++;
            Health = status == CopilotSourceStatus.Unavailable
                ? CopilotSourceHealth.Unavailable
                : CopilotSourceHealth.Healthy;
            return true;
        }

        public void Stop()
        {
            StopCount++;
            Health = CopilotSourceHealth.Unknown;
        }

        public void Dispose()
        {
            if (DisposeCount > 0)
            {
                return;
            }

            Stop();
            DisposeCount++;
        }

        public void Emit(long generation, CopilotEvent copilotEvent)
            => EmitBatch(generation, copilotEvent);

        public void EmitBatch(long generation, params CopilotEvent[] copilotEvents)
            => EventsReceived?.Invoke(this, new CopilotSourceEventsEventArgs(generation, copilotEvents));

        public void EmitStatus(long generation, CopilotSourceStatus status)
            => StatusChanged?.Invoke(this, new CopilotSourceStatusEventArgs(generation, status));
    }

    private sealed class FakeClock : ICopilotClock
    {
        private readonly DateTimeOffset _now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        public DateTimeOffset Now => _now;
    }
}
