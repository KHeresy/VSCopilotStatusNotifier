using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotOutputMonitorIntegrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";
    private const string Session2 = "22222222-2222-2222-2222-222222222222";

    [TestMethod]
    public void Poll_EventSubscriberComException_DoesNotMarkSourceUnavailable()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var monitor = new CopilotOutputMonitor(source.Dte, log, new FakeCopilotClock(Now));
        var observed = new List<CopilotEvent>();
        var secondSubscriberObserved = new List<CopilotEvent>();
        var unavailableCount = 0;
        var throwOnNextEvent = true;
        monitor.SourceUnavailable += (_, _) => unavailableCount++;
        monitor.EventsReceived += (_, e) =>
        {
            observed.AddRange(e.Events);
            if (throwOnNextEvent)
            {
                throwOnNextEvent = false;
                throw new COMException("Notification subscriber failed.");
            }
        };
        monitor.EventsReceived += (_, e) => secondSubscriberObserved.AddRange(e.Events);

        monitor.Poll();
        source.AppendLine(SendStart(Session1));
        monitor.Poll();

        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, unavailableCount);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(1, secondSubscriberObserved.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[0].Kind);
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot Output event dispatch", log.Errors[0].Area);
        Assert.IsInstanceOfType(log.Errors[0].Exception, typeof(COMException));

        source.AppendLine(SendComplete(Session1));
        monitor.Poll();

        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, unavailableCount);
        Assert.AreEqual(2, observed.Count);
        Assert.AreEqual(2, secondSubscriberObserved.Count);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[1].Kind);
    }

    [TestMethod]
    public void OutputAdapter_EventSubscriberException_DoesNotSkipCoordinator()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(monitor, clock, log);
        adapter.EventsReceived += (_, _) => throw new InvalidOperationException("Diagnostic subscriber failed.");
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        coordinator.TransitionReceived += (_, e) => observed.Add(e.Event);
        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));

        coordinator.Poll(isForeground: false);

        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[0].Kind);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot source adapter event dispatch", log.Errors[0].Area);
    }

    [TestMethod]
    public void OutputAdapter_StatusSubscriberException_DoesNotSkipCoordinator()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(monitor, clock, log);
        adapter.StatusChanged += (_, _) => throw new InvalidOperationException("Diagnostic subscriber failed.");
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var statuses = new List<CopilotSourceStatus>();
        coordinator.StatusChanged += (_, e) => statuses.Add(e.Status);
        coordinator.Start();

        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        CollectionAssert.AreEqual(new[] { CopilotSourceStatus.Available }, statuses.ToArray());
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot source adapter status dispatch", log.Errors[0].Area);
    }

    [TestMethod]
    public void OutputAdapter_EventSubscriberRestart_DoesNotPublishStaleEventToLaterSubscribers()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        var restart = true;
        var laterGenerations = new List<long>();
        adapter.EventsReceived += (_, _) =>
        {
            if (restart)
            {
                restart = false;
                adapter.Stop();
                adapter.Start(2);
            }
        };
        adapter.EventsReceived += (_, e) => laterGenerations.Add(e.Generation);
        adapter.Start(1);
        adapter.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));

        adapter.Poll(isForeground: false);

        Assert.AreEqual(0, laterGenerations.Count);

        adapter.Poll(isForeground: false);
        source.AppendLine(SendStart(Session2));
        adapter.Poll(isForeground: false);

        CollectionAssert.AreEqual(new[] { 2L }, laterGenerations.ToArray());
    }

    [TestMethod]
    public void OutputAdapter_StatusSubscriberRestart_DoesNotPublishStaleStatusToLaterSubscribers()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        var restart = true;
        var laterGenerations = new List<long>();
        adapter.StatusChanged += (_, _) =>
        {
            if (restart)
            {
                restart = false;
                adapter.Stop();
                adapter.Start(2);
            }
        };
        adapter.StatusChanged += (_, e) => laterGenerations.Add(e.Generation);
        adapter.Start(1);

        adapter.Poll(isForeground: false);

        Assert.AreEqual(0, laterGenerations.Count);

        adapter.Poll(isForeground: false);

        CollectionAssert.AreEqual(new[] { 2L }, laterGenerations.ToArray());
    }

    [TestMethod]
    public void Poll_SourceAvailableSubscriberComException_DoesNotMarkSourceUnavailable()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var monitor = new CopilotOutputMonitor(source.Dte, log, new FakeCopilotClock(Now));
        var observed = new List<CopilotEvent>();
        var unavailableCount = 0;
        monitor.SourceAvailable += (_, _) => throw new COMException("Available subscriber failed.");
        monitor.SourceUnavailable += (_, _) => unavailableCount++;
        monitor.EventsReceived += (_, e) => observed.AddRange(e.Events);

        monitor.Poll();
        source.AppendLine(SendStart(Session1));
        monitor.Poll();

        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, unavailableCount);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[0].Kind);
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot Output available dispatch", log.Errors[0].Area);
    }

    [TestMethod]
    public void Poll_SourceResetSubscriberComException_ReadsFirstNewBatch()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var monitor = new CopilotOutputMonitor(source.Dte, log, new FakeCopilotClock(Now));
        var observed = new List<CopilotEvent>();
        var resetCount = 0;
        var unavailableCount = 0;
        monitor.SourceReset += (_, _) =>
        {
            resetCount++;
            throw new COMException("Reset subscriber failed.");
        };
        monitor.SourceUnavailable += (_, _) => unavailableCount++;
        monitor.EventsReceived += (_, e) => observed.AddRange(e.Events);

        monitor.Poll();
        source.AppendLine(SendStart(Session1));
        monitor.Poll();
        observed.Clear();
        source.ReplaceText(SendComplete(Session1) + "\r\n");
        monitor.Poll();
        Assert.AreEqual(0, observed.Count);
        monitor.Poll();

        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(1, resetCount);
        Assert.AreEqual(0, unavailableCount);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[0].Kind);
        Assert.AreEqual(1, log.Errors.Count);
        Assert.AreEqual("Copilot Output reset dispatch", log.Errors[0].Area);
    }

    [TestMethod]
    public void Poll_SourceUnavailableSubscriberComException_IsContained()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var monitor = new CopilotOutputMonitor(source.Dte, log, new FakeCopilotClock(Now));
        var unavailableCount = 0;
        monitor.SourceUnavailable += (_, _) =>
        {
            unavailableCount++;
            throw new COMException("Unavailable subscriber failed.");
        };

        monitor.Poll();
        source.RemovePane();
        monitor.Poll();

        Assert.IsFalse(monitor.IsAttached);
        Assert.AreEqual(1, unavailableCount);
        Assert.AreEqual(2, log.Errors.Count);
        Assert.AreEqual("Copilot Output polling", log.Errors[0].Area);
        Assert.AreEqual("Copilot Output unavailable dispatch", log.Errors[1].Area);
    }

    [TestMethod]
    public void Poll_ToastComException_DoesNotResetOtherSessionsInSameBatch()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(monitor, clock);
        using var sourceCoordinator = new CopilotSourceCoordinator(adapter, core);
        var dispatcher = new ThrowingToastDispatcher();
        using var notificationCoordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings();
        var dispatchFailures = new List<CopilotNotificationErrorEventArgs>();
        var terminalSessionIds = new List<string>();
        var unavailableCount = 0;
        notificationCoordinator.DispatchFailed += (_, e) => dispatchFailures.Add(e);
        sourceCoordinator.StatusChanged += (_, e) =>
        {
            if (e.Status == CopilotSourceStatus.Unavailable)
            {
                unavailableCount++;
            }
        };
        sourceCoordinator.TransitionReceived += (_, e) =>
        {
            foreach (var output in e.Transition.Outputs)
            {
                if (output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                {
                    terminalSessionIds.Add(output.Terminal.SessionId);
                    notificationCoordinator.DispatchTerminal(output.Terminal, settings, () => "VS");
                }
            }
        };

        sourceCoordinator.Start();
        sourceCoordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        source.AppendLine(SendStart(Session2));
        source.AppendLine(SendComplete(Session1));
        source.AppendLine(SendComplete(Session2));
        sourceCoordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Healthy, sourceCoordinator.Health);
        Assert.AreEqual(0, unavailableCount);
        Assert.AreEqual(0, log.Errors.Count);
        Assert.AreEqual(2, dispatchFailures.Count);
        Assert.IsTrue(dispatchFailures.All(failure =>
            failure.Channel == "Toast" && failure.Exception is COMException));
        CollectionAssert.AreEqual(new[] { Session1, Session2 }, terminalSessionIds);
        Assert.AreEqual(0, core.GetSnapshot(Now).ActiveSessionCount);
        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void Poll_AskUserQuestionFlow_RaisesWaitingForAnswerAndClearsOnToolComplete()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        monitor.EventsReceived += (_, e) =>
        {
            foreach (var copilotEvent in e.Events)
            {
                core.Process(CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, isForeground: false));
            }
        };

        void PollLine(string line)
        {
            source.AppendLine(line);
            core.BeginPoll();
            monitor.Poll();
        }

        core.BeginPoll();
        monitor.Poll();
        PollLine(SendStart(Session1));
        PollLine("[CliBackend Information] << [id=f4af333a parent=1cf2e4a1 agent=-] ToolExecutionStart toolCallId=call_82245ef6e6094a1ea187cc6c name=ask_user args=\"{}\"");
        PollLine("[CliBackend Information] << [id=cef3d78f parent=f4af333a agent=-] HookStartEvent (type=hook.start)");
        PollLine("[CliBackend Information] << [id=469dfcb3 parent=cef3d78f agent=-] HookEndEvent (type=hook.end)");
        PollLine("[CliBackend Information] << [id=e98ea372 parent=469dfcb3 agent=- ephemeral] UserInputRequestedEvent (type=user_input.requested)");
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, core.GetSnapshot(Now).Activity);
        PollLine("[CliBackend Information] << [id=6c098507 parent=469dfcb3 agent=-] ToolExecutionComplete toolCallId=call_82245ef6e6094a1ea187cc6c success=True \"User selected: ...\"");
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        PollLine(SendComplete(Session1));
        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, core.GetSnapshot(Now).ActiveSessionCount);
        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, log.Errors.Count);
    }

    [TestMethod]
    public void Poll_ToolShellOutputContainingUserInputRequested_DoesNotRaiseWaitingForAnswer()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        var observed = new List<CopilotEvent>();
        monitor.EventsReceived += (_, e) =>
        {
            foreach (var copilotEvent in e.Events)
            {
                observed.Add(copilotEvent);
                core.Process(CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, isForeground: false));
            }
        };

        void PollLine(string line)
        {
            source.AppendLine(line);
            core.BeginPoll();
            monitor.Poll();
        }

        core.BeginPoll();
        monitor.Poll();
        PollLine(SendStart(Session1));
        PollLine("[CliBackend Information] << [id=toolstart1 parent=root1 agent=-] ToolExecutionStart toolCallId=call_310938647ee64b23a043f277 name=read_file args=\"{}\"");
        PollLine("08:20:40:967\t[CliBackend Information] << [id=542b9912 parent=toolstart1 agent=- ephemeral] ToolShellOutput toolCallId=call_310938647ee64b23a043f277 sequence=89 stream=stdout len=198 \" `UserInputRequestedEvent (type=user_input.requested)`（`q.log` 未輸出 `Questions asked`）。⏎\"");

        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        Assert.IsFalse(observed.Any(item => item.Kind == CopilotEventKind.QuestionsAsked));

        PollLine("[CliBackend Information] << [id=toolcomplete1 parent=toolstart1 agent=-] ToolExecutionComplete toolCallId=call_310938647ee64b23a043f277 success=True \"done\"");
        PollLine(SendComplete(Session1));

        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, core.GetSnapshot(Now).ActiveSessionCount);
        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, log.Errors.Count);
    }

    [TestMethod]
    public void Poll_ToolWaitCategoriesFlowThroughCoreAndRestoreLowerPriorityWaits()
    {
        var source = new FakeCopilotOutputSource();
        var log = new CopilotStatusNotifierLog();
        var clock = new FakeCopilotClock(Now);
        var monitor = new CopilotOutputMonitor(source.Dte, log, clock);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        var observed = new List<CopilotEvent>();
        monitor.EventsReceived += (_, e) =>
        {
            foreach (var copilotEvent in e.Events)
            {
                observed.Add(copilotEvent);
                core.Process(CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, isForeground: false));
            }
        };

        void PollLine(string line)
        {
            source.AppendLine(line);
            core.BeginPoll();
            monitor.Poll();
        }

        core.BeginPoll();
        monitor.Poll();
        PollLine(SendStart(Session1));
        PollLine("[CliBackend Information] << [14] ToolExecutionStart toolCallId=other_mode name=debugger_wait args=\"{\"waitMode\":\"WaitForBreakpoint\"}\"");
        PollLine("[CliBackend Information] << [14] ToolExecutionStart toolCallId=other_tool name=unknown_tool args=\"{\"waitMode\":\"WaitUI\"}\"");
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        PollLine("[CliBackend Information] << [14] ToolExecutionComplete toolCallId=other_mode success=True");
        PollLine("[CliBackend Information] << [14] ToolExecutionComplete toolCallId=other_tool success=True");

        PollLine("[CliBackend Information] << [14] ToolExecutionStart toolCallId=action name=debugger_wait args=\"{\"waitMode\":\"WaitUI\"}\"");
        Assert.AreEqual(CopilotActivity.WaitingForAction, core.GetSnapshot(Now).Activity);
        PollLine("[CliBackend Information] << [14] ToolExecutionStart toolCallId=question name=ask_question args={\"questions\":[]}");
        Assert.AreEqual(CopilotActivity.WaitingForAction, core.GetSnapshot(Now).Activity);
        PollLine($"[Conversations Information] [ask_question] Questions asked for session {Session1}");
        Assert.AreEqual(CopilotActivity.WaitingForAnswer, core.GetSnapshot(Now).Activity);
        PollLine("[CliBackend Information] tool result: name=ask_question brokerCallId=question isError=False");
        Assert.AreEqual(CopilotActivity.WaitingForAction, core.GetSnapshot(Now).Activity);
        PollLine("[CliBackend Information] << [14] ToolExecutionComplete toolCallId=action success=True");
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        PollLine(SendComplete(Session1));
        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, core.GetSnapshot(Now).ActiveSessionCount);

        var starts = observed.Where(item => item.Kind == CopilotEventKind.ToolStarted).ToArray();
        CollectionAssert.AreEqual(
            new[] { ToolWaitKind.None, ToolWaitKind.None, ToolWaitKind.UserAction, ToolWaitKind.Answer },
            starts.Select(item => item.Tool.WaitKind).ToArray());
        Assert.AreEqual("debugger_wait", starts[2].Tool.Name);
        Assert.AreEqual("action", starts[2].Tool.Id);
        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, log.Errors.Count);
    }

    [TestMethod]
    public void OutputAdapter_InitialAttachSkipsExistingOutput()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        source.AppendLine(SendStart(Session1));
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        var availableCount = 0;
        coordinator.TransitionReceived += (_, e) => observed.Add(e.Event);
        coordinator.StatusChanged += (_, e) =>
        {
            if (e.Status == CopilotSourceStatus.Available)
            {
                availableCount++;
            }
        };

        coordinator.Start();
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, observed.Count);
        Assert.AreEqual(1, availableCount);

        source.AppendLine(SendComplete(Session1));
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[0].Kind);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);

        coordinator.Stop();
        coordinator.Start();
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        Assert.AreEqual(2, availableCount);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void OutputAdapter_TruncationResetsWithoutTerminalOrDuplicateEvents()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        var terminals = new List<CopilotTerminalEventArgs>();
        var statuses = new List<CopilotSourceStatus>();
        coordinator.TransitionReceived += (_, e) =>
        {
            observed.Add(e.Event);
            terminals.AddRange(e.Transition.Outputs
                .Where(output => output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                .Select(output => output.Terminal));
        };
        coordinator.StatusChanged += (_, e) => statuses.Add(e.Status);

        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);

        source.ReplaceText(SendComplete(Session1) + "\r\n");
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, adapter.ResetCount);
        CollectionAssert.AreEqual(
            new[] { CopilotSourceStatus.Available, CopilotSourceStatus.Reset },
            statuses.ToArray());
        Assert.AreEqual(0, terminals.Count);

        coordinator.Poll(isForeground: false);
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(2, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[1].Kind);
        Assert.AreEqual(0, terminals.Count);
    }

    [TestMethod]
    public void Poll_CrLfAppendAndIdlePoll_DoNotResetOrReplayEvents()
    {
        var source = new FakeCopilotOutputSource();
        var monitor = new CopilotOutputMonitor(
            source.Dte,
            new CopilotStatusNotifierLog(),
            new FakeCopilotClock(Now));
        var observed = new List<CopilotEvent>();
        var resetCount = 0;
        monitor.SourceReset += (_, _) => resetCount++;
        monitor.EventsReceived += (_, e) => observed.AddRange(e.Events);
        monitor.Poll();
        source.AppendLine(SendStart(Session1));
        monitor.Poll();
        source.AppendLine(SendComplete(Session1));

        monitor.Poll();
        monitor.Poll();

        Assert.IsTrue(monitor.IsAttached);
        Assert.AreEqual(0, resetCount);
        Assert.AreEqual(2, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[0].Kind);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[1].Kind);
    }

    [TestMethod]
    public void OutputAdapter_EqualLengthReplacementResetsAndReadsNewBatch()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        var statuses = new List<CopilotSourceStatus>();
        coordinator.TransitionReceived += (_, e) => observed.Add(e.Event);
        coordinator.StatusChanged += (_, e) => statuses.Add(e.Status);
        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        var replacement = SendStart(Session2) + "\r\n";
        Assert.AreEqual(SendStart(Session1).Length + 2, replacement.Length);

        source.ReplaceText(replacement);
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(1, adapter.ResetCount);
        CollectionAssert.AreEqual(
            new[] { CopilotSourceStatus.Available, CopilotSourceStatus.Reset },
            statuses.ToArray());

        coordinator.Poll(isForeground: false);

        Assert.AreEqual(2, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[1].Kind);
        Assert.AreEqual(Session2, observed[1].SessionId);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void OutputAdapter_LongerReplacementResetsAndReadsFirstNewEvents()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        var terminals = new List<CopilotTerminalEventArgs>();
        coordinator.TransitionReceived += (_, e) =>
        {
            observed.Add(e.Event);
            terminals.AddRange(e.Transition.Outputs
                .Where(output => output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                .Select(output => output.Terminal));
        };
        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        var replacement = SendStart(Session2) + "\r\n" + SendComplete(Session2) + "\r\n";
        Assert.IsTrue(replacement.Length > SendStart(Session1).Length + 2);

        source.ReplaceText(replacement);
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(0, terminals.Count);
        Assert.AreEqual(1, adapter.ResetCount);

        coordinator.Poll(isForeground: false);
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(3, observed.Count);
        Assert.AreEqual(CopilotEventKind.SendStarted, observed[1].Kind);
        Assert.AreEqual(CopilotEventKind.SendCompleted, observed[2].Kind);
        Assert.AreEqual(Session2, observed[1].SessionId);
        Assert.AreEqual(Session2, observed[2].SessionId);
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session2, terminals[0].SessionId);
        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
    }

    [TestMethod]
    public void OutputAdapter_UnavailableReconnectSkipsBacklogWithoutFabricatedTerminal()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var observed = new List<CopilotEvent>();
        var terminals = new List<CopilotTerminalEventArgs>();
        var statuses = new List<CopilotSourceStatus>();
        coordinator.TransitionReceived += (_, e) =>
        {
            observed.Add(e.Event);
            terminals.AddRange(e.Transition.Outputs
                .Where(output => output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                .Select(output => output.Terminal));
        };
        coordinator.StatusChanged += (_, e) => statuses.Add(e.Status);

        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);

        source.RemovePane();
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Unavailable, coordinator.Health);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, terminals.Count);

        source.AppendLine(SendComplete(Session1));
        source.RestorePane();
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotSourceHealth.Healthy, coordinator.Health);
        Assert.AreEqual(CopilotActivity.Idle, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(1, observed.Count);
        Assert.AreEqual(0, terminals.Count);

        source.AppendLine(SendStart(Session2));
        source.AppendLine(SendComplete(Session2));
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(3, observed.Count);
        Assert.AreEqual(1, terminals.Count);
        Assert.AreEqual(Session2, terminals[0].SessionId);
        CollectionAssert.AreEqual(
            new[]
            {
                CopilotSourceStatus.Available,
                CopilotSourceStatus.Unavailable,
                CopilotSourceStatus.Available,
            },
            statuses.ToArray());
    }

    [TestMethod]
    public void OutputAdapter_ReplayDoesNotNotifyAndLiveCompletionIsNotDuplicated()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var dispatcher = new RecordingToastDispatcher();
        using var notificationCoordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings();
        coordinator.TransitionReceived += (_, e) =>
        {
            foreach (var output in e.Transition.Outputs)
            {
                if (output.Kind == CopilotStateCoreOutputKind.TerminalReached)
                {
                    notificationCoordinator.DispatchTerminal(output.Terminal, settings, () => "VS");
                }
            }
        };

        coordinator.Start();
        coordinator.Poll(isForeground: false);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        source.AppendLine("[CliBackend Information] [restore] replaying 1 persisted event(s) into the firehose.");
        source.AppendLine($"[CliBackend Information] Send failed. session={Session1}, error=Replayed failure.");
        source.AppendLine($"[CliBackend Information] [restore] silent resume of session {Session1}; not replaying history.");
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(Now).Activity);
        Assert.AreEqual(0, dispatcher.ToastActivities.Count);

        source.AppendLine(SendComplete(Session1));
        coordinator.Poll(isForeground: false);
        coordinator.Poll(isForeground: false);

        Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        CollectionAssert.AreEqual(
            new[] { CopilotActivity.Succeeded },
            dispatcher.ToastActivities.ToArray());
    }

    [TestMethod]
    public void OutputAdapter_AutoApprovedRawPermissionSplitAcrossPolls_DoesNotShowWaiting()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var dispatcher = new RecordingToastDispatcher();
        using var notificationCoordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings();

        coordinator.Start();
        coordinator.Poll(isForeground: false);
        notificationCoordinator.ApplySettings(CopilotActivity.Idle);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        clock.Now = Now.AddSeconds(1);
        source.AppendLine("[CliBackend Information] << [id=1f0bc20c parent=057c9aa1 agent=-] PermissionRequested requestId=req_1 kind=custom-tool toolCallId=toolu_1");
        coordinator.Poll(isForeground: false);

        for (var i = 0; i < 6; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(250);
            coordinator.Poll(isForeground: false);
            coordinator.Tick(new CopilotStateCoreTick(clock.Now, false));
            notificationCoordinator.DispatchSnapshot(core.GetSnapshot(clock.Now).Activity, false, settings, "VS");
        }

        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(clock.Now).Activity);
        CollectionAssert.AreEqual(
            new[] { CopilotActivity.Busy },
            dispatcher.ToastActivities.ToArray());

        source.AppendLine("[CliBackend Information] << [id=1f0bc20d parent=057c9aa1 agent=-] PermissionCompleted requestId=req_1 result=approved");
        coordinator.Poll(isForeground: false);
        coordinator.Tick(new CopilotStateCoreTick(clock.Now, false));
        notificationCoordinator.DispatchSnapshot(core.GetSnapshot(clock.Now).Activity, false, settings, "VS");

        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(clock.Now).Activity);
        CollectionAssert.AreEqual(
            new[] { CopilotActivity.Busy },
            dispatcher.ToastActivities.ToArray());
    }

    [TestMethod]
    public void OutputAdapter_ManualReadPermissionPending_ShowsWaitingPermission()
    {
        var source = new FakeCopilotOutputSource();
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var adapter = new CopilotOutputSourceAdapter(
            new CopilotOutputMonitor(source.Dte, new CopilotStatusNotifierLog(), clock),
            clock);
        using var coordinator = new CopilotSourceCoordinator(adapter, core);
        var dispatcher = new RecordingToastDispatcher();
        using var notificationCoordinator = new CopilotNotificationCoordinator(dispatcher);
        var settings = CreateSettings();

        coordinator.Start();
        coordinator.Poll(isForeground: false);
        notificationCoordinator.ApplySettings(CopilotActivity.Idle);
        source.AppendLine(SendStart(Session1));
        coordinator.Poll(isForeground: false);
        clock.Now = Now.AddSeconds(1);
        source.AppendLine("[CliBackend Information] << [id=3b819618 parent=6bdd61d4 agent=-] PermissionRequested requestId=8d2d4fbd-a26b-4e36-90eb-1bf7431a797a kind=read toolCallId=call_566e6b8b5cc84626a3c4aded title=Read S:\\_mcp\\LookingGlass\\package.json");
        coordinator.Poll(isForeground: false);

        for (var i = 0; i < 6; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(250);
            coordinator.Poll(isForeground: false);
            coordinator.Tick(new CopilotStateCoreTick(clock.Now, false));
            notificationCoordinator.DispatchSnapshot(core.GetSnapshot(clock.Now).Activity, false, settings, "VS");
        }

        Assert.AreEqual(CopilotActivity.WaitingForPermission, core.GetSnapshot(clock.Now).Activity);
        CollectionAssert.AreEqual(
            new[] { CopilotActivity.Busy, CopilotActivity.WaitingForPermission },
            dispatcher.ToastActivities.ToArray());

        source.AppendLine("[CliBackend Information] << [id=1f0bc20d parent=057c9aa1 agent=-] PermissionCompleted requestId=8d2d4fbd-a26b-4e36-90eb-1bf7431a797a result=approved");
        coordinator.Poll(isForeground: false);
        coordinator.Tick(new CopilotStateCoreTick(clock.Now, false));
        notificationCoordinator.DispatchSnapshot(core.GetSnapshot(clock.Now).Activity, false, settings, "VS");

        Assert.AreEqual(CopilotActivity.Busy, core.GetSnapshot(clock.Now).Activity);
        CollectionAssert.AreEqual(
            new[] { CopilotActivity.Busy, CopilotActivity.WaitingForPermission, CopilotActivity.Busy },
            dispatcher.ToastActivities.ToArray());
    }

    private static string SendStart(string sessionId)
        => $"[CliBackend Information] Send start. session={sessionId}, promptChars=1, chatMode=(default), conversationMode=interactive, agentMode=Interactive.";

    private static string SendComplete(string sessionId)
        => $"[CliBackend Information] Send complete. session={sessionId}, elapsedMs=1.";

    private static CopilotNotificationSettings CreateSettings()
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
        var rows = states.Select(state => new CopilotNotificationRow(
            state.Item2,
            overlay: true,
            flash: true,
            toast: true)).ToList();
        Assert.IsTrue(CopilotNotificationSettings.TryCreate(rows, rows, out var settings, out var error), error);
        return settings;
    }

    private sealed class RecordingToastDispatcher : ICopilotNotificationDispatcher
    {
        public bool IsToastAvailable => true;
        public List<CopilotActivity> ToastActivities { get; } = new();

        public void SetOverlay(CopilotActivity activity)
        {
        }

        public void SetFlash(CopilotActivity activity, bool enabled)
        {
        }

        public void ShowToast(CopilotActivity activity, string visualStudioTitle)
            => ToastActivities.Add(activity);

        public void DismissToasts()
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingToastDispatcher : ICopilotNotificationDispatcher
    {
        public bool IsToastAvailable => true;

        public void SetOverlay(CopilotActivity activity)
        {
        }

        public void SetFlash(CopilotActivity activity, bool enabled)
        {
        }

        public void ShowToast(CopilotActivity activity, string visualStudioTitle)
            => throw new COMException("Toast failed.");

        public void DismissToasts()
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }
    }

    }
