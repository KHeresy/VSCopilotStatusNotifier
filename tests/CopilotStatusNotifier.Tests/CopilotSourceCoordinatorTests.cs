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
        using var coordinator = new CopilotSourceCoordinator(adapter);
        var transitions = new List<CopilotSourceTransitionEventArgs>();
        var statuses = new List<CopilotSourceStatusEventArgs>();
        coordinator.TransitionReceived += (_, e) => transitions.Add(e);
        coordinator.StatusChanged += (_, e) => statuses.Add(e);

        var firstGeneration = coordinator.Start();
        Assert.AreEqual(firstGeneration, coordinator.Start());
        Assert.AreEqual(1, adapter.StartCount);

        adapter.Emit(firstGeneration, Start(Session1));
        Assert.AreEqual(1, adapter.ProcessEventCount);
        Assert.AreEqual(1, transitions.Count);
        Assert.AreEqual(CopilotActivity.Busy, adapter.StateCore.GetSnapshot(Now).Activity);

        coordinator.Stop();
        coordinator.Stop();
        Assert.AreEqual(1, adapter.StopCount);
        Assert.AreEqual(CopilotActivity.Idle, adapter.StateCore.GetSnapshot(Now).Activity);

        var secondGeneration = coordinator.Start();
        Assert.AreNotEqual(firstGeneration, secondGeneration);
        adapter.Emit(firstGeneration, CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now, Session1));
        adapter.EmitStatus(firstGeneration, CopilotSourceStatus.Unavailable);

        Assert.AreEqual(1, adapter.ProcessEventCount);
        Assert.AreEqual(0, adapter.ProcessStatusCount);
        Assert.AreEqual(1, transitions.Count);
        Assert.AreEqual(0, statuses.Count);
        Assert.AreEqual(CopilotActivity.Idle, adapter.StateCore.GetSnapshot(Now).Activity);

        adapter.Emit(secondGeneration, Start(Session2));
        Assert.AreEqual(2, adapter.ProcessEventCount);
        Assert.AreEqual(2, transitions.Count);
        Assert.AreEqual(CopilotActivity.Busy, adapter.StateCore.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void Dispose_UnsubscribesAndReleasesSourceResources()
    {
        var adapter = new FakeSourceAdapter();
        var coordinator = new CopilotSourceCoordinator(adapter);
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
    public void ShadowSource_DoesNotProcessOrPublishLiveTransitions()
    {
        var adapter = new FakeSourceAdapter();
        using var coordinator = new CopilotSourceCoordinator(adapter, CopilotSourceRole.Shadow);
        var transitionCount = 0;
        var statusCount = 0;
        coordinator.TransitionReceived += (_, _) => transitionCount++;
        coordinator.StatusChanged += (_, _) => statusCount++;
        var generation = coordinator.Start();

        adapter.Emit(generation, Start(Session1));
        adapter.Emit(generation, CopilotEvent.ForSession(CopilotEventKind.SendFailed, Now, Session1));
        adapter.EmitStatus(generation, CopilotSourceStatus.Available);

        Assert.AreEqual(0, adapter.ProcessEventCount);
        Assert.AreEqual(0, transitionCount);
        Assert.AreEqual(1, statusCount);
        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        Assert.AreEqual(CopilotActivity.Idle, adapter.StateCore.GetSnapshot(Now).Activity);
    }

    private static CopilotEvent Start(string sessionId)
        => CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, sessionId);

    private sealed class FakeSourceAdapter : ICopilotSourceAdapter
    {
        private readonly FakeClock _clock = new();
        private long _generation;

        public FakeSourceAdapter()
        {
            StateCore = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: _clock), _clock);
        }

        public event EventHandler<CopilotSourceEventsEventArgs> EventsReceived;
        public event EventHandler<CopilotSourceStatusEventArgs> StatusChanged;

        public ICopilotStateCore StateCore { get; }
        public CopilotSourceHealth Health { get; private set; } = CopilotSourceHealth.Unknown;
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int PollCount { get; private set; }
        public int ProcessEventCount { get; private set; }
        public int ProcessStatusCount { get; private set; }
        public bool HasSubscribers => EventsReceived != null || StatusChanged != null;

        public void Start(long generation)
        {
            _generation = generation;
            StartCount++;
            Health = CopilotSourceHealth.Unknown;
            StateCore.Reset();
        }

        public void Poll(bool isForeground)
        {
            PollCount++;
            StateCore.BeginPoll();
        }

        public CopilotStateCoreTransition ProcessEvent(long generation, CopilotEvent copilotEvent)
        {
            if (generation != _generation)
            {
                return null;
            }

            ProcessEventCount++;
            return StateCore.Process(CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, false));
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
            if (status != CopilotSourceStatus.Available)
            {
                StateCore.Reset();
            }

            return true;
        }

        public void Stop()
        {
            StopCount++;
            Health = CopilotSourceHealth.Unknown;
            StateCore.Reset();
        }

        public void Dispose()
        {
            if (DisposeCount > 0)
            {
                return;
            }

            Stop();
            DisposeCount++;
            StateCore.Dispose();
        }

        public void Emit(long generation, CopilotEvent copilotEvent)
            => EventsReceived?.Invoke(this, new CopilotSourceEventsEventArgs(generation, new[] { copilotEvent }));

        public void EmitStatus(long generation, CopilotSourceStatus status)
            => StatusChanged?.Invoke(this, new CopilotSourceStatusEventArgs(generation, status));
    }

    private sealed class FakeClock : ICopilotClock
    {
        private readonly DateTimeOffset _now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        public DateTimeOffset Now => _now;
    }
}
