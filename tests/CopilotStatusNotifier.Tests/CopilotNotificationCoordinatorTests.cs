using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotNotificationCoordinatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void SnapshotDispatch_AppliesForegroundBackgroundSettingsAndDedupesToast()
    {
        var settings = CreateSettings(
            _ => (false, false, false),
            _ => (true, true, true));
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);

        var background = coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, "VS");
        Assert.AreEqual(CopilotActivity.Busy, background.OverlayActivity);
        Assert.IsTrue(background.FlashEnabled);
        Assert.AreEqual(CopilotToastDecision.Notify, background.ToastDecision);
        Assert.AreEqual(1, dispatcher.ToastActivities.Count);

        var repeated = coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, "VS");
        Assert.AreEqual(CopilotToastDecision.AlreadyNotified, repeated.ToastDecision);
        Assert.AreEqual(1, dispatcher.ToastActivities.Count);

        var foreground = coordinator.DispatchSnapshot(CopilotActivity.Busy, true, settings, "VS");
        Assert.AreEqual(CopilotActivity.Idle, foreground.OverlayActivity);
        Assert.IsFalse(foreground.FlashEnabled);
        Assert.AreEqual(CopilotToastDecision.Disabled, foreground.ToastDecision);
        Assert.AreEqual(1, dispatcher.ToastActivities.Count);
        Assert.AreEqual(3, dispatcher.OverlayActivities.Count);
        Assert.AreEqual(3, dispatcher.FlashActivities.Count);
    }

    [TestMethod]
    public void SnapshotDispatch_PreservesOverlayFlashToastOrder()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);

        var plan = coordinator.DispatchSnapshot(
            CopilotActivity.Busy,
            false,
            CreateSettings(_ => (true, true, true), _ => (true, true, true)),
            "Visual Studio");

        Assert.AreEqual(CopilotToastDecision.Notify, plan.ToastDecision);
        CollectionAssert.AreEqual(
            new[] { "Overlay:Busy", "Flash:Busy:True", "Toast:Busy" },
            dispatcher.Calls);
        CollectionAssert.AreEqual(new[] { "Visual Studio" }, dispatcher.ToastTitles);
    }

    [TestMethod]
    public void SnapshotDispatch_ChannelFailuresDoNotBlockOtherChannels()
    {
        var dispatcher = new FakeNotificationDispatcher();
        dispatcher.Failures.Add("Overlay");
        dispatcher.Failures.Add("Flash");
        dispatcher.Failures.Add("Toast");
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var failedChannels = new List<string>();
        coordinator.DispatchFailed += (_, e) => failedChannels.Add(e.Channel);

        coordinator.DispatchSnapshot(
            CopilotActivity.Busy,
            false,
            CreateSettings(_ => (true, true, true), _ => (true, true, true)),
            "VS");

        CollectionAssert.AreEqual(
            new[] { "Overlay:Busy", "Flash:Busy:True", "Toast:Busy" },
            dispatcher.Calls);
        CollectionAssert.AreEqual(new[] { "Overlay", "Flash", "Toast" }, failedChannels);
    }

    [TestMethod]
    public void SnapshotDispatch_LazyTitleSkipsDisabledDuplicateAndUnavailableToast()
    {
        var settings = CreateSettings(
            _ => (false, false, false),
            _ => (true, true, true));
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var titleReads = 0;
        string ReadTitle()
        {
            titleReads++;
            return "VS";
        }

        coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, ReadTitle);
        coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, ReadTitle);
        coordinator.DispatchSnapshot(CopilotActivity.Busy, true, settings, ReadTitle);

        Assert.AreEqual(1, titleReads);
        Assert.AreEqual(1, dispatcher.ToastActivities.Count);

        var unavailableDispatcher = new FakeNotificationDispatcher { IsToastAvailable = false };
        using var unavailableCoordinator = new CopilotNotificationCoordinator(unavailableDispatcher);
        var plan = unavailableCoordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, ReadTitle);

        Assert.AreEqual(CopilotToastDecision.Notify, plan.ToastDecision);
        Assert.AreEqual(1, titleReads);
        Assert.AreEqual(0, unavailableDispatcher.ToastActivities.Count);
        CollectionAssert.AreEqual(
            new[] { "Overlay:Busy", "Flash:Busy:True" },
            unavailableDispatcher.Calls);
    }

    [TestMethod]
    public void TerminalDispatch_LazyTitleSkipsDisabledAndUnavailableToast()
    {
        var titleReads = 0;
        string ReadTitle()
        {
            titleReads++;
            return "VS";
        }

        var disabledDispatcher = new FakeNotificationDispatcher();
        using var disabledCoordinator = new CopilotNotificationCoordinator(disabledDispatcher);
        var disabledSettings = CreateSettings(
            _ => (true, true, false),
            _ => (true, true, false));
        var terminal = new CopilotTerminalEventArgs(CopilotTerminalOutcome.Succeeded, Session1, false);

        Assert.AreEqual(
            CopilotToastDecision.Disabled,
            disabledCoordinator.DispatchTerminal(terminal, disabledSettings, ReadTitle));
        Assert.AreEqual(0, titleReads);

        var unavailableDispatcher = new FakeNotificationDispatcher { IsToastAvailable = false };
        using var unavailableCoordinator = new CopilotNotificationCoordinator(unavailableDispatcher);
        var enabledSettings = CreateSettings(_ => (true, true, true), _ => (true, true, true));

        Assert.AreEqual(
            CopilotToastDecision.Notify,
            unavailableCoordinator.DispatchTerminal(terminal, enabledSettings, ReadTitle));
        Assert.AreEqual(0, titleReads);
        Assert.AreEqual(0, unavailableDispatcher.ToastActivities.Count);
    }

    [TestMethod]
    public void ToastTitleFailures_AreIsolatedToToastChannel()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var failures = new List<CopilotNotificationErrorEventArgs>();
        coordinator.DispatchFailed += (_, e) => failures.Add(e);
        var settings = CreateSettings(_ => (true, true, true), _ => (true, true, true));
        string ReadTitle() => throw new COMException("DTE unavailable.");

        var plan = coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, ReadTitle);
        var decision = coordinator.DispatchTerminal(
            new CopilotTerminalEventArgs(CopilotTerminalOutcome.Succeeded, Session1, false),
            settings,
            ReadTitle);

        Assert.AreEqual(CopilotToastDecision.Notify, plan.ToastDecision);
        Assert.AreEqual(CopilotToastDecision.Notify, decision);
        CollectionAssert.AreEqual(
            new[] { "Overlay:Busy", "Flash:Busy:True" },
            dispatcher.Calls);
        Assert.AreEqual(0, dispatcher.ToastActivities.Count);
        Assert.AreEqual(2, failures.Count);
        Assert.IsTrue(failures.All(failure =>
            failure.Channel == "Toast" && failure.Exception is COMException));
    }

    [TestMethod]
    public void Reset_ClearsAggregateToastDeduplicationAndResetsDispatcher()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings(_ => (true, true, true), _ => (true, true, true));

        coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, "VS");
        coordinator.Reset();
        coordinator.DispatchSnapshot(CopilotActivity.Busy, false, settings, "VS");

        Assert.AreEqual(2, dispatcher.ToastActivities.Count);
        Assert.AreEqual(1, dispatcher.ResetCount);
        Assert.AreEqual(CopilotActivity.Idle, dispatcher.OverlayActivities[1]);
        Assert.AreEqual(CopilotActivity.Busy, dispatcher.OverlayActivities.Last());
    }

    [TestMethod]
    public void TerminalDispatch_RespectsToastSettings()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings(_ => (true, true, false), _ => (true, true, false));

        var decision = coordinator.DispatchTerminal(
            new CopilotTerminalEventArgs(CopilotTerminalOutcome.Succeeded, Session1, false),
            settings,
            "VS");

        Assert.AreEqual(CopilotToastDecision.Disabled, decision);
        Assert.AreEqual(0, dispatcher.ToastActivities.Count);
    }

    [TestMethod]
    public void TerminalDispatch_StateMachineNotifiesOncePerSessionAndAllowsSessionReuse()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings(_ => (true, true, true), _ => (true, true, true));
        var machine = new CopilotStateMachine();
        machine.TerminalReached += (_, e) => coordinator.DispatchTerminal(e, settings, "VS");

        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session2), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(1), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(1), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(2), Session2), false);

        Assert.AreEqual(2, dispatcher.ToastActivities.Count);

        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now.AddSeconds(3), Session1), false);
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now.AddSeconds(4), Session1), false);

        Assert.AreEqual(3, dispatcher.ToastActivities.Count);
        Assert.IsTrue(dispatcher.ToastActivities.All(activity => activity == CopilotActivity.Succeeded));
    }

    [TestMethod]
    public void OverlappingActionWaits_NotifyOnlyOnceWhileAggregateActivityIsUnchanged()
    {
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings(_ => (true, true, true), _ => (true, true, true));
        var machine = new CopilotStateMachine();
        machine.Process(CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1), false);
        machine.Process(CopilotEvent.ForToolStart(Now, "first", "debugger_wait", ToolWaitKind.UserAction), false);
        coordinator.DispatchSnapshot(machine.GetSnapshot(Now).Activity, false, settings, "VS");
        machine.Process(CopilotEvent.ForToolStart(Now, "second", "debugger_wait", ToolWaitKind.UserAction), false);
        coordinator.DispatchSnapshot(machine.GetSnapshot(Now).Activity, false, settings, "VS");
        machine.Process(CopilotEvent.ForToolComplete(Now, "first", true), false);
        coordinator.DispatchSnapshot(machine.GetSnapshot(Now).Activity, false, settings, "VS");

        CollectionAssert.AreEqual(new[] { CopilotActivity.WaitingForAction }, dispatcher.ToastActivities);
        machine.Process(CopilotEvent.ForToolComplete(Now, "second", true), false);
        coordinator.DispatchSnapshot(machine.GetSnapshot(Now).Activity, false, settings, "VS");
        CollectionAssert.AreEqual(new[] { CopilotActivity.WaitingForAction, CopilotActivity.Busy }, dispatcher.ToastActivities);
    }

    [TestMethod]
    public void OnReturnedToForeground_StopsFlashDismissesToastsAndSuppressesSameActivityUntilBackgroundOrChange()
    {
        var settings = CreateSettings(
            _ => (true, true, false),
            _ => (true, true, true));
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);

        var backgroundPlan = coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, false, settings, "VS");
        Assert.IsTrue(backgroundPlan.FlashEnabled);
        dispatcher.Calls.Clear();

        coordinator.OnReturnedToForeground(CopilotActivity.WaitingForPermission);
        var foregroundSame = coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, true, settings, "VS");

        CollectionAssert.AreEqual(
            new[]
            {
                "Flash:WaitingForPermission:False",
                "ToastDismiss",
                "Overlay:WaitingForPermission",
                "Flash:WaitingForPermission:False",
            },
            dispatcher.Calls);
        Assert.IsFalse(foregroundSame.FlashEnabled);
        Assert.AreEqual(1, dispatcher.DismissToastCount);

        var backgroundAgain = coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, false, settings, "VS");
        Assert.IsTrue(backgroundAgain.FlashEnabled);
    }

    [TestMethod]
    public void OnReturnedToForeground_AllowsForegroundFlashWhenActivityChanges()
    {
        var settings = CreateSettings(
            _ => (true, true, false),
            _ => (true, true, true));
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);

        coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, false, settings, "VS");
        coordinator.OnReturnedToForeground(CopilotActivity.WaitingForPermission);
        var suppressed = coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, true, settings, "VS");
        Assert.IsFalse(suppressed.FlashEnabled);

        var changedToAnswer = coordinator.DispatchSnapshot(CopilotActivity.WaitingForAnswer, true, settings, "VS");
        Assert.IsTrue(changedToAnswer.FlashEnabled);

        coordinator.DispatchSnapshot(CopilotActivity.Busy, true, settings, "VS");
        var permissionAgain = coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, true, settings, "VS");
        Assert.IsTrue(permissionAgain.FlashEnabled);
    }

    [TestMethod]
    public void OnReturnedToForeground_IsolatesFailuresAndSkipsUnavailableToast()
    {
        var failingDispatcher = new FakeNotificationDispatcher();
        failingDispatcher.Failures.Add("Flash");
        failingDispatcher.Failures.Add("ToastDismiss");
        using var failingCoordinator = new CopilotNotificationCoordinator(failingDispatcher);
        var failedChannels = new List<string>();
        failingCoordinator.DispatchFailed += (_, e) => failedChannels.Add(e.Channel);

        failingCoordinator.OnReturnedToForeground(CopilotActivity.WaitingForPermission);

        CollectionAssert.AreEqual(
            new[] { "Flash:WaitingForPermission:False", "ToastDismiss" },
            failingDispatcher.Calls);
        CollectionAssert.AreEqual(new[] { "Flash", "ToastDismiss" }, failedChannels);

        var unavailableDispatcher = new FakeNotificationDispatcher { IsToastAvailable = false };
        using var unavailableCoordinator = new CopilotNotificationCoordinator(unavailableDispatcher);

        unavailableCoordinator.OnReturnedToForeground(CopilotActivity.WaitingForPermission);

        CollectionAssert.AreEqual(
            new[] { "Flash:WaitingForPermission:False" },
            unavailableDispatcher.Calls);
        Assert.AreEqual(0, unavailableDispatcher.DismissToastCount);
    }

    [TestMethod]
    public void Reset_ClearsForegroundFlashSuppression()
    {
        var settings = CreateSettings(
            _ => (true, true, false),
            _ => (true, true, true));
        var dispatcher = new FakeNotificationDispatcher();
        using var coordinator = new CopilotNotificationCoordinator(dispatcher);

        coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, false, settings, "VS");
        coordinator.OnReturnedToForeground(CopilotActivity.WaitingForPermission);
        Assert.IsFalse(coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, true, settings, "VS").FlashEnabled);

        coordinator.Reset();

        Assert.IsTrue(coordinator.DispatchSnapshot(CopilotActivity.WaitingForPermission, true, settings, "VS").FlashEnabled);
    }

    private static CopilotNotificationSettings CreateSettings(
        Func<CopilotActivity, (bool Overlay, bool Flash, bool Toast)> foreground,
        Func<CopilotActivity, (bool Overlay, bool Flash, bool Toast)> background)
    {
        var states = new[]
        {
            (CopilotActivity.Busy, "Working"),
            (CopilotActivity.WaitingForAnswer, "Waiting for an answer"),
            (CopilotActivity.WaitingForPermission, "Waiting for permission"),
            (CopilotActivity.WaitingForAction, "Waiting for user action"),
            (CopilotActivity.Succeeded, "Succeeded"),
            (CopilotActivity.Cancelled, "Cancelled"),
            (CopilotActivity.Failed, "Failed"),
        };
        var foregroundRows = new List<CopilotNotificationRow>();
        var backgroundRows = new List<CopilotNotificationRow>();
        foreach (var state in states)
        {
            var foregroundChannels = foreground(state.Item1);
            var backgroundChannels = background(state.Item1);
            foregroundRows.Add(new CopilotNotificationRow(
                state.Item2,
                foregroundChannels.Overlay,
                foregroundChannels.Flash,
                foregroundChannels.Toast));
            backgroundRows.Add(new CopilotNotificationRow(
                state.Item2,
                backgroundChannels.Overlay,
                backgroundChannels.Flash,
                backgroundChannels.Toast));
        }

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(
            foregroundRows,
            backgroundRows,
            out var settings,
            out var error), error);
        return settings;
    }

    private sealed class FakeNotificationDispatcher : ICopilotNotificationDispatcher
    {
        public bool IsToastAvailable { get; set; } = true;
        public List<string> Calls { get; } = new();
        public List<CopilotActivity> OverlayActivities { get; } = new();
        public List<CopilotActivity> FlashActivities { get; } = new();
        public List<CopilotActivity> ToastActivities { get; } = new();
        public List<string> ToastTitles { get; } = new();
        public HashSet<string> Failures { get; } = new(StringComparer.Ordinal);
        public int DismissToastCount { get; private set; }
        public int ResetCount { get; private set; }

        public void SetOverlay(CopilotActivity activity)
        {
            Calls.Add($"Overlay:{activity}");
            OverlayActivities.Add(activity);
            ThrowIfFailed("Overlay");
        }

        public void SetFlash(CopilotActivity activity, bool enabled)
        {
            Calls.Add($"Flash:{activity}:{enabled}");
            FlashActivities.Add(activity);
            ThrowIfFailed("Flash");
        }

        public void ShowToast(CopilotActivity activity, string visualStudioTitle)
        {
            Calls.Add($"Toast:{activity}");
            ToastActivities.Add(activity);
            ToastTitles.Add(visualStudioTitle);
            ThrowIfFailed("Toast");
        }

        public void DismissToasts()
        {
            Calls.Add("ToastDismiss");
            DismissToastCount++;
            ThrowIfFailed("ToastDismiss");
        }

        public void Reset()
        {
            ResetCount++;
            OverlayActivities.Add(CopilotActivity.Idle);
            ThrowIfFailed("Reset");
        }

        public void Dispose()
        {
        }

        private void ThrowIfFailed(string channel)
        {
            if (Failures.Contains(channel))
            {
                throw new InvalidOperationException($"Fake {channel} failure.");
            }
        }
    }
}
