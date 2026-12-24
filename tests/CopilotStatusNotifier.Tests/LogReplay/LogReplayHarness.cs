using System.Globalization;
using System.Text.RegularExpressions;

namespace CopilotStatusNotifier.Tests.LogReplay;

internal sealed class LogReplayResult
{
    public List<CopilotActivity> Transitions { get; } = new();
    public List<DateTimeOffset> TransitionTimes { get; } = new();
    public List<CopilotStateCoreOutput> Outputs { get; } = new();
    public List<CopilotTerminalEventArgs> Terminals { get; } = new();
    public List<CopilotDiagnosticEventArgs> Diagnostics { get; } = new();
    public int HistoryImportedCount { get; set; }
    public int ReplayImportedCount { get; set; }
    public int QuarantinedCount { get; set; }
    public DateTimeOffset StartTime { get; set; }
    public DateTimeOffset EndTime { get; set; }
    public int PollCount { get; set; }
    public int LineCount { get; set; }
    public int SkippedLineCount { get; set; }
}

internal static class LogReplayHarness
{
    private static readonly Regex TimestampRegex = new(
        @"^(\d{2}):(\d{2}):(\d{2}):(\d{3})\s",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static LogReplayResult Run(
        LogReplayScenario scenario,
        LogReplayDefaults defaults,
        string logDirectory)
    {
        if (scenario == null)
        {
            throw new ArgumentNullException(nameof(scenario));
        }

        if (defaults == null)
        {
            throw new ArgumentNullException(nameof(defaults));
        }

        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory is required.", nameof(logDirectory));
        }

        var logPath = Path.Combine(logDirectory, scenario.LogFile);
        var lines = ReadLogLines(logPath, defaults.BaseDate, out var skippedLineCount);
        if (lines.Count == 0)
        {
            throw new InvalidOperationException(
                $"Log file '{scenario.LogFile}' contains no timestamped lines.");
        }

        var pollInterval = TimeSpan.FromMilliseconds(defaults.PollIntervalMs);
        if (pollInterval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("pollIntervalMs must be greater than zero.");
        }

        var tailSimulation = TimeSpan.FromMilliseconds(
            scenario.TailSimulationMs ?? defaults.TailSimulationMs);
        var isForeground = defaults.IsForeground;

        var firstTimestamp = lines[0].Timestamp;
        var lastTimestamp = lines[lines.Count - 1].Timestamp;
        var startTime = firstTimestamp - pollInterval;

        var clock = new FakeCopilotClock(startTime);
        var source = new FakeCopilotOutputSource();
        var monitor = new CopilotOutputMonitor(source.Dte, log: null, clock: clock);
        var adapter = new CopilotOutputSourceAdapter(monitor, clock);
        var stateMachine = new CopilotStateMachine(clock: clock);
        var stateCore = new CopilotStateCoreAdapter(stateMachine, clock);
        var coordinator = new CopilotSourceCoordinator(
            adapter,
            stateCore,
            CopilotSourceRole.Primary,
            log: null);

        var result = new LogReplayResult
        {
            StartTime = startTime,
            EndTime = startTime,
            LineCount = lines.Count,
            SkippedLineCount = skippedLineCount,
        };

        coordinator.TransitionReceived += (_, e) => CollectOutputs(e.Transition, result);

        try
        {
            coordinator.Start();

            // Attach to the empty pane before any log line is appended so the
            // initial Idle state is observed.
            clock.Now = startTime;
            coordinator.Poll(isForeground);
            var initialTick = coordinator.Tick(new CopilotStateCoreTick(startTime, isForeground));
            CollectOutputs(initialTick, result);
            RecordActivity(result, initialTick.Snapshot.Activity, startTime);

            var lineIndex = 0;
            var pollTime = firstTimestamp;
            var endTime = lastTimestamp + tailSimulation;

            while (true)
            {
                clock.Now = pollTime;

                while (lineIndex < lines.Count && lines[lineIndex].Timestamp <= pollTime)
                {
                    source.AppendLine(lines[lineIndex].Text);
                    lineIndex++;
                }

                coordinator.Poll(isForeground);
                var tick = coordinator.Tick(new CopilotStateCoreTick(pollTime, isForeground));
                CollectOutputs(tick, result);
                RecordActivity(result, tick.Snapshot.Activity, pollTime);
                result.PollCount++;
                result.EndTime = pollTime;

                if (lineIndex >= lines.Count && pollTime >= endTime)
                {
                    break;
                }

                pollTime += pollInterval;
            }

            result.HistoryImportedCount = stateCore.HistoryImportedEventCount;
            result.ReplayImportedCount = stateCore.ReplayImportedEventCount;
            result.QuarantinedCount = stateCore.QuarantinedEventCount;
        }
        finally
        {
            coordinator.Dispose();
        }

        return result;
    }

    private static List<LogLine> ReadLogLines(string path, string baseDate, out int skippedLineCount)
    {
        var date = DateTime.ParseExact(baseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lines = new List<LogLine>();
        skippedLineCount = 0;

        foreach (var rawLine in File.ReadLines(path))
        {
            var match = TimestampRegex.Match(rawLine);
            if (!match.Success)
            {
                skippedLineCount++;
                continue;
            }

            var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var second = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
            var millisecond = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
            var timestamp = new DateTimeOffset(
                date.Year,
                date.Month,
                date.Day,
                hour,
                minute,
                second,
                millisecond,
                TimeSpan.Zero);
            lines.Add(new LogLine(timestamp, rawLine));
        }

        return lines;
    }

    private static void CollectOutputs(CopilotStateCoreTransition transition, LogReplayResult result)
    {
        if (transition?.Outputs == null)
        {
            return;
        }

        foreach (var output in transition.Outputs)
        {
            result.Outputs.Add(output);
            if (output.Kind == CopilotStateCoreOutputKind.Diagnostic && output.Diagnostic != null)
            {
                result.Diagnostics.Add(output.Diagnostic);
            }
            else if (output.Kind == CopilotStateCoreOutputKind.TerminalReached && output.Terminal != null)
            {
                result.Terminals.Add(output.Terminal);
            }
        }
    }

    private static void RecordActivity(
        LogReplayResult result,
        CopilotActivity activity,
        DateTimeOffset time)
    {
        if (result.Transitions.Count == 0 || result.Transitions[result.Transitions.Count - 1] != activity)
        {
            result.Transitions.Add(activity);
            result.TransitionTimes.Add(time);
        }
    }

    private readonly struct LogLine
    {
        public LogLine(DateTimeOffset timestamp, string text)
        {
            Timestamp = timestamp;
            Text = text;
        }

        public DateTimeOffset Timestamp { get; }
        public string Text { get; }
    }
}
