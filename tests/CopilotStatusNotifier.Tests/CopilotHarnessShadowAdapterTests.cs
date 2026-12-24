using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotHarnessShadowAdapterTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";

    [TestMethod]
    public void Start_MapsObservationsAndPublishesWithGeneration()
    {
        var source = new FakeObservationSource();
        using var adapter = new CopilotHarnessShadowAdapter(
            source,
            dispatch: action => action());
        var batches = new List<CopilotSourceEventsEventArgs>();
        adapter.EventsReceived += (_, e) => batches.Add(e);

        adapter.Start(7);
        source.Emit(Observation(CopilotHarnessObservationKind.RespondingStarted));

        Assert.AreEqual(1, source.StartCount);
        Assert.AreEqual(1, batches.Count);
        Assert.AreEqual(7, batches[0].Generation);
        Assert.AreEqual(CopilotEventKind.SendStarted, batches[0].Events.Single().Kind);
        Assert.AreEqual(Session1, batches[0].Events.Single().SessionId);
    }

    [TestMethod]
    public void StopAndRestart_DropsQueuedDispatchFromPreviousGeneration()
    {
        var source = new FakeObservationSource();
        var pending = new List<Action>();
        using var adapter = new CopilotHarnessShadowAdapter(
            source,
            dispatch: pending.Add);
        var batches = new List<CopilotSourceEventsEventArgs>();
        adapter.EventsReceived += (_, e) => batches.Add(e);

        adapter.Start(1);
        source.Emit(Observation(CopilotHarnessObservationKind.RespondingStarted));
        Assert.AreEqual(1, pending.Count);

        adapter.Stop();
        adapter.Start(2);
        pending[0]();
        Assert.AreEqual(0, batches.Count);

        source.Emit(Observation(CopilotHarnessObservationKind.RespondingStarted));
        Assert.AreEqual(2, pending.Count);
        pending[1]();
        Assert.AreEqual(1, batches.Count);
        Assert.AreEqual(2, batches[0].Generation);
    }

    [TestMethod]
    public void SourceStatus_IsForwardedAndUpdatesHealth()
    {
        var source = new FakeObservationSource();
        using var adapter = new CopilotHarnessShadowAdapter(
            source,
            dispatch: action => action());
        var statuses = new List<CopilotSourceStatusEventArgs>();
        adapter.StatusChanged += (_, e) => statuses.Add(e);

        adapter.Start(3);
        source.EmitStatus(CopilotSourceStatus.Available);

        Assert.AreEqual(1, statuses.Count);
        Assert.AreEqual(3, statuses[0].Generation);
        Assert.AreEqual(CopilotSourceStatus.Available, statuses[0].Status);
        Assert.IsTrue(adapter.ProcessStatus(statuses[0].Generation, statuses[0].Status));
        Assert.AreEqual(CopilotSourceHealth.Healthy, adapter.Health);
    }

    [TestMethod]
    public void Poll_IsNoOpForPushBasedSource()
    {
        var source = new FakeObservationSource();
        using var adapter = new CopilotHarnessShadowAdapter(
            source,
            dispatch: action => action());

        adapter.Start(1);
        adapter.Poll(isForeground: true);
        adapter.Poll(isForeground: false);

        Assert.AreEqual(0, source.PollCount);
    }

    [TestMethod]
    public void Dispose_UnsubscribesAndStopsSource()
    {
        var source = new FakeObservationSource();
        var adapter = new CopilotHarnessShadowAdapter(
            source,
            dispatch: action => action());
        var eventCount = 0;
        adapter.EventsReceived += (_, _) => eventCount++;
        adapter.Start(1);

        adapter.Dispose();
        adapter.Dispose();
        source.Emit(Observation(CopilotHarnessObservationKind.RespondingStarted));

        Assert.AreEqual(0, eventCount);
        Assert.AreEqual(2, source.StopCount);
        Assert.AreEqual(1, source.DisposeCount);
        Assert.IsFalse(source.HasSubscribers);
    }

    private static CopilotHarnessObservation Observation(CopilotHarnessObservationKind kind)
        => new()
        {
            Kind = kind,
            Timestamp = Now,
            SessionId = Session1,
        };

    private sealed class FakeObservationSource : ICopilotHarnessObservationSource
    {
        public event EventHandler<CopilotHarnessObservationEventArgs> ObservationReceived;
        public event EventHandler<CopilotSourceStatus> StatusChanged;

        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int PollCount { get; private set; }
        public bool HasSubscribers => ObservationReceived != null || StatusChanged != null;

        public void Start()
            => StartCount++;

        public void Stop()
            => StopCount++;

        public void Dispose()
        {
            if (DisposeCount > 0)
            {
                return;
            }

            Stop();
            DisposeCount++;
        }

        public void Emit(CopilotHarnessObservation observation)
            => ObservationReceived?.Invoke(this, new CopilotHarnessObservationEventArgs(observation));

        public void EmitStatus(CopilotSourceStatus status)
            => StatusChanged?.Invoke(this, status);
    }
}