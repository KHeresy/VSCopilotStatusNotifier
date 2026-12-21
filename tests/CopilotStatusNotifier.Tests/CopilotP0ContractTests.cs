using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotP0ContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void AggregateToast_NonTerminalTransitionNotifiesOnce()
    {
        var coordinator = new CopilotToastCoordinator();
        var settings = CreateSettings(_ => true);

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
        Assert.AreEqual(
            CopilotToastDecision.AlreadyNotified,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.WaitingForAnswer, isForeground: false, settings));
    }

    [TestMethod]
    public void AggregateToast_DisabledActivityUpdatesBaseline()
    {
        var coordinator = new CopilotToastCoordinator();
        var disabled = CreateSettings(activity => activity != CopilotActivity.Busy);
        var enabled = CreateSettings(_ => true);

        Assert.AreEqual(
            CopilotToastDecision.Disabled,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, disabled));
        Assert.AreEqual(
            CopilotToastDecision.AlreadyNotified,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, enabled));
        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.WaitingForAnswer, isForeground: false, enabled));
    }

    [TestMethod]
    public void AggregateToast_TerminalActivitiesRemainPerSession()
    {
        var coordinator = new CopilotToastCoordinator();
        var settings = CreateSettings(_ => true);

        foreach (var activity in new[]
                 {
                     CopilotActivity.Succeeded,
                     CopilotActivity.Cancelled,
                     CopilotActivity.Failed,
                 })
        {
            Assert.AreEqual(
                CopilotToastDecision.TerminalHandledPerSession,
                coordinator.Evaluate(activity, isForeground: false, settings),
                activity.ToString());
        }

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
    }

    [TestMethod]
    public void AggregateToast_ApplyingSettingsSuppressesCurrentActivity()
    {
        var coordinator = new CopilotToastCoordinator();
        var settings = CreateSettings(_ => true);

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));

        coordinator.ApplySettings(CopilotActivity.WaitingForAnswer);

        Assert.AreEqual(
            CopilotToastDecision.AlreadyNotified,
            coordinator.Evaluate(CopilotActivity.WaitingForAnswer, isForeground: false, settings));
        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
    }

    [TestMethod]
    public void AggregateToast_ResetAllowsANewTransitionNotification()
    {
        var coordinator = new CopilotToastCoordinator();
        var settings = CreateSettings(_ => true);

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
        coordinator.Reset();

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            coordinator.Evaluate(CopilotActivity.Busy, isForeground: false, settings));
    }

    [TestMethod]
    public void SourceHealth_UnavailableIsDistinctFromHealthyAndTerminalState()
    {
        var tracker = new CopilotSourceHealthTracker();

        Assert.AreEqual(CopilotSourceHealth.Unknown, tracker.Health);
        tracker.MarkAvailable(Now);
        Assert.AreEqual(CopilotSourceHealth.Healthy, tracker.Health);

        tracker.MarkUnavailable(Now.AddSeconds(1));

        Assert.AreEqual(CopilotSourceHealth.Unavailable, tracker.Health);
        Assert.AreEqual(Now.AddSeconds(1), tracker.LastObservedAt);
        Assert.AreEqual(0, tracker.ResetCount);
    }

    [TestMethod]
    public void SourceHealth_ResetTracksResynchronizationAndRecovery()
    {
        var tracker = new CopilotSourceHealthTracker();
        tracker.MarkUnavailable(Now);
        tracker.MarkReset(Now.AddSeconds(1));

        Assert.AreEqual(CopilotSourceHealth.Healthy, tracker.Health);
        Assert.AreEqual(1, tracker.ResetCount);
        Assert.AreEqual(Now.AddSeconds(1), tracker.LastObservedAt);

        tracker.MarkAvailable(Now.AddSeconds(2));
        Assert.AreEqual(CopilotSourceHealth.Healthy, tracker.Health);
        Assert.AreEqual(1, tracker.ResetCount);
    }

    [TestMethod]
    public void Attribution_CoreRetainsSingleActiveFallbackAndQuarantinesAmbiguity()
    {
        var resolver = new CopilotAttributionResolver();
        var unscopedEvent = CopilotEvent.Simple(CopilotEventKind.ActivityObserved, Now);

        var attributed = resolver.Resolve(unscopedEvent, new[] { Session1 });
        Assert.IsTrue(attributed.IsAttributed);
        Assert.AreEqual(Session1, attributed.SessionId);
        Assert.AreEqual("single active session", attributed.Reason);

        var ambiguous = resolver.Resolve(unscopedEvent, new[] { Session1, Session2 });
        Assert.IsFalse(ambiguous.IsAttributed);
        Assert.AreEqual("multiple active sessions", ambiguous.Reason);
    }

    [TestMethod]
    public void ClockDrivenStateMachine_PreservesIdleTimeoutAndPollBoundaries()
    {
        var clock = new FakeCopilotClock(Now);
        var machine = new CopilotStateMachine(clock: clock);
        machine.BeginPoll();
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1), false);
        machine.Process(
            CopilotEvent.ForPermissionRequest(Now.AddSeconds(1), "req_1", "shell", "toolu_1"),
            false);

        clock.Now = Now.AddSeconds(2);
        machine.BeginPoll();
        machine.BeginPoll();
        machine.BeginPoll();
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot().Activity);
        machine.BeginPoll();
        Assert.AreEqual(CopilotActivity.WaitingForPermission, machine.GetSnapshot().Activity);

        machine.Process(CopilotEvent.ForPermissionComplete(Now.AddSeconds(2), "req_1", "approved"), false);
        machine.Process(CopilotEvent.Simple(CopilotEventKind.SessionIdle, Now.AddSeconds(2)), false);
        clock.Now = Now.AddSeconds(7.9);
        machine.Tick(false);
        Assert.AreEqual(CopilotActivity.Busy, machine.GetSnapshot().Activity);

        clock.Now = Now.AddSeconds(8);
        machine.Tick(false);
        Assert.AreEqual(CopilotActivity.Idle, machine.GetSnapshot().Activity);
    }

    private static CopilotNotificationSettings CreateSettings(Func<CopilotActivity, bool> toastEnabled)
    {
        var rows = new List<CopilotNotificationRow>();
        foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
        {
            if (activity == CopilotActivity.Idle)
            {
                continue;
            }

            rows.Add(new CopilotNotificationRow(
                GetStateName(activity),
                overlay: false,
                flash: false,
                toast: toastEnabled(activity)));
        }

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(rows, rows, out var settings, out var error), error);
        return settings;
    }

    private static string GetStateName(CopilotActivity activity)
        => activity switch
        {
            CopilotActivity.Busy => "Working",
            CopilotActivity.WaitingForAnswer => "Waiting for an answer",
            CopilotActivity.WaitingForPermission => "Waiting for permission",
            CopilotActivity.WaitingForAction => "Waiting for user action",
            CopilotActivity.Succeeded => "Succeeded",
            CopilotActivity.Cancelled => "Cancelled",
            CopilotActivity.Failed => "Failed",
            _ => throw new ArgumentOutOfRangeException(nameof(activity)),
        };

    private sealed class FakeCopilotClock : ICopilotClock
    {
        public FakeCopilotClock(DateTimeOffset now)
        {
            Now = now;
        }

        public DateTimeOffset Now { get; set; }
    }
}
