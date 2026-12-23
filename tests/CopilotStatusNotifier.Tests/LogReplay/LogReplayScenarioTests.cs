using System.Globalization;
using System.Runtime.Serialization.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests.LogReplay;

[TestClass]
public sealed class LogReplayScenarioTests
{
    private static readonly Lazy<LogReplayScenarioSet> ScenarioSet = new(LoadScenarioSet);

    public static IEnumerable<object[]> Scenarios
    {
        get
        {
            foreach (var scenario in ScenarioSet.Value.Scenarios)
            {
                yield return new object[] { scenario.Id };
            }
        }
    }

    [TestMethod]
    public void ScenarioSet_IsValid()
    {
        var set = ScenarioSet.Value;
        Assert.AreEqual(1, set.Version, "Unsupported scenarios.json version.");
        Assert.IsNotNull(set.Defaults);
        Assert.IsTrue(set.Defaults.PollIntervalMs > 0, "pollIntervalMs must be greater than zero.");
        Assert.IsTrue(
            DateTime.TryParseExact(
                set.Defaults.BaseDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _),
            $"Invalid baseDate '{set.Defaults.BaseDate}'.");
        Assert.IsNotNull(set.Scenarios);
        Assert.IsTrue(set.Scenarios.Count > 0, "No scenarios defined.");

        var logDirectory = FindLogPatternDirectory();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var logFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceLogFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var scenario in set.Scenarios)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(scenario.Id), "Scenario id is required.");
            Assert.IsTrue(ids.Add(scenario.Id), $"Duplicate scenario id '{scenario.Id}'.");
            Assert.IsFalse(
                string.IsNullOrWhiteSpace(scenario.LogFile),
                $"Scenario '{scenario.Id}' has no logFile.");
            Assert.IsTrue(
                scenario.LogFile.EndsWith(".log", StringComparison.OrdinalIgnoreCase) &&
                !scenario.LogFile.EndsWith(".min.log", StringComparison.OrdinalIgnoreCase),
                $"Scenario '{scenario.Id}' logFile '{scenario.LogFile}' must be a simplified .log file.");
            Assert.IsTrue(
                logFiles.Add(scenario.LogFile),
                $"Log file '{scenario.LogFile}' is referenced by more than one scenario.");
            Assert.IsTrue(
                File.Exists(Path.Combine(logDirectory, scenario.LogFile)),
                $"Log file '{scenario.LogFile}' does not exist.");
            Assert.IsFalse(
                string.IsNullOrWhiteSpace(scenario.SourceLogFile),
                $"Scenario '{scenario.Id}' has no sourceLogFile.");
            Assert.AreEqual(
                "raw/" + scenario.LogFile,
                scenario.SourceLogFile,
                $"Scenario '{scenario.Id}' sourceLogFile '{scenario.SourceLogFile}' must be 'raw/{scenario.LogFile}'.");
            Assert.IsTrue(
                sourceLogFiles.Add(scenario.SourceLogFile),
                $"Source log file '{scenario.SourceLogFile}' is referenced by more than one scenario.");

            Assert.IsNotNull(
                scenario.ExpectedTransitions,
                $"Scenario '{scenario.Id}' has no expectedTransitions.");
            Assert.IsTrue(
                scenario.ExpectedTransitions.Count > 0,
                $"Scenario '{scenario.Id}' has no expectedTransitions.");
            foreach (var transition in scenario.ExpectedTransitions)
            {
                Assert.IsTrue(
                    Enum.TryParse<CopilotActivity>(transition.Activity, ignoreCase: false, out _),
                    $"Scenario '{scenario.Id}' has unknown activity '{transition.Activity}'.");
            }

            foreach (var forbidden in scenario.ForbiddenActivities ?? new List<string>())
            {
                Assert.IsTrue(
                    Enum.TryParse<CopilotActivity>(forbidden, ignoreCase: false, out _),
                    $"Scenario '{scenario.Id}' has unknown forbidden activity '{forbidden}'.");
            }

            foreach (var session in scenario.PerSession ?? new List<LogReplayExpectedSession>())
            {
                Assert.IsFalse(
                    string.IsNullOrWhiteSpace(session.SessionId),
                    $"Scenario '{scenario.Id}' has a perSession entry without sessionId.");
                Assert.IsTrue(
                    Enum.TryParse<CopilotTerminalOutcome>(session.TerminalOutcome, ignoreCase: false, out _),
                    $"Scenario '{scenario.Id}' has unknown terminalOutcome '{session.TerminalOutcome}'.");
            }
        }

        var actualLogFiles = Directory
            .GetFiles(logDirectory, "*.log")
            .Select(Path.GetFileName)
            .ToList();
        foreach (var actualLogFile in actualLogFiles)
        {
            Assert.IsTrue(
                logFiles.Contains(actualLogFile),
                $"Log file '{actualLogFile}' is not referenced by any scenario.");
        }

        Assert.AreEqual(
            0,
            Directory.GetFiles(logDirectory, "*.min.log").Length,
            "Simplified logs must use the .log extension; .min.log files are no longer used.");
    }

    [DataTestMethod]
    [DynamicData(nameof(Scenarios), DynamicDataSourceType.Property)]
    public void Replay_MatchesExpectedTransitions(string scenarioId)
    {
        var set = ScenarioSet.Value;
        var scenario = set.Scenarios.Single(s => s.Id == scenarioId);
        var logDirectory = FindLogPatternDirectory();
        var result = LogReplayHarness.Run(scenario, set.Defaults, logDirectory);

        var expected = scenario.ExpectedTransitions
            .Select(t => (CopilotActivity)Enum.Parse(typeof(CopilotActivity), t.Activity))
            .ToList();
        var message = BuildFailureMessage(scenario, result, expected);

        CollectionAssert.AreEqual(expected, result.Transitions, message);

        foreach (var forbidden in scenario.ForbiddenActivities ?? new List<string>())
        {
            var activity = (CopilotActivity)Enum.Parse(typeof(CopilotActivity), forbidden);
            Assert.IsFalse(
                result.Transitions.Contains(activity),
                $"{message}\nForbidden activity observed: {forbidden}");
        }

        for (var i = 0; i < scenario.ExpectedTransitions.Count; i++)
        {
            var withinMs = scenario.ExpectedTransitions[i].WithinMs;
            if (!withinMs.HasValue || i == 0)
            {
                continue;
            }

            var elapsed = result.TransitionTimes[i] - result.TransitionTimes[i - 1];
            Assert.IsTrue(
                elapsed <= TimeSpan.FromMilliseconds(withinMs.Value),
                $"{message}\nTransition {i} ({expected[i]}) took {elapsed.TotalMilliseconds:N0} ms, expected within {withinMs.Value} ms.");
        }

        foreach (var expectedDiagnostic in scenario.ExpectedDiagnostics ?? new List<LogReplayExpectedDiagnostic>())
        {
            Assert.IsTrue(
                result.Diagnostics.Any(d =>
                    string.Equals(d.Area, expectedDiagnostic.Area, StringComparison.Ordinal) &&
                    (expectedDiagnostic.MessageContains == null ||
                     (d.Message != null && d.Message.Contains(expectedDiagnostic.MessageContains)))),
                $"{message}\nExpected diagnostic not found: area={expectedDiagnostic.Area}, messageContains={expectedDiagnostic.MessageContains}");
        }

        foreach (var expectedSession in scenario.PerSession ?? new List<LogReplayExpectedSession>())
        {
            var outcome = (CopilotTerminalOutcome)Enum.Parse(
                typeof(CopilotTerminalOutcome),
                expectedSession.TerminalOutcome);
            Assert.IsTrue(
                result.Terminals.Any(t =>
                    string.Equals(t.SessionId, expectedSession.SessionId, StringComparison.OrdinalIgnoreCase) &&
                    t.Outcome == outcome),
                $"{message}\nExpected terminal not found: session={expectedSession.SessionId}, outcome={outcome}");
        }

        if (scenario.ExpectedHistoryImportedCount.HasValue)
        {
            Assert.AreEqual(
                scenario.ExpectedHistoryImportedCount.Value,
                result.HistoryImportedCount,
                $"{message}\nHistoryImportedCount mismatch.");
        }

        if (scenario.ExpectedReplayImportedCount.HasValue)
        {
            Assert.AreEqual(
                scenario.ExpectedReplayImportedCount.Value,
                result.ReplayImportedCount,
                $"{message}\nReplayImportedCount mismatch.");
        }

        if (scenario.ExpectedQuarantinedCount.HasValue)
        {
            Assert.AreEqual(
                scenario.ExpectedQuarantinedCount.Value,
                result.QuarantinedCount,
                $"{message}\nQuarantinedCount mismatch.");
        }
    }

    private static string BuildFailureMessage(
        LogReplayScenario scenario,
        LogReplayResult result,
        IReadOnlyList<CopilotActivity> expected)
    {
        var actual = string.Join(", ", result.Transitions);
        var expectedText = string.Join(", ", expected);
        var diagnostics = string.Join(
            " | ",
            result.Diagnostics.Select(d => $"{d.Area}: {d.Message}"));
        var terminals = string.Join(
            " | ",
            result.Terminals.Select(t => $"{t.SessionId}:{t.Outcome}"));
        return
            $"Scenario: {scenario.Id}\n" +
            $"Log: {scenario.LogFile}\n" +
            $"SourceLog: {scenario.SourceLogFile}\n" +
            $"Expected: {expectedText}\n" +
            $"Actual:   {actual}\n" +
            $"Polls: {result.PollCount}, Lines: {result.LineCount}, Skipped: {result.SkippedLineCount}\n" +
            $"HistoryImported: {result.HistoryImportedCount}, ReplayImported: {result.ReplayImportedCount}, Quarantined: {result.QuarantinedCount}\n" +
            $"Diagnostics: {diagnostics}\n" +
            $"Terminals: {terminals}";
    }

    private static LogReplayScenarioSet LoadScenarioSet()
    {
        var logDirectory = FindLogPatternDirectory();
        var jsonPath = Path.Combine(logDirectory, "scenarios.json");
        using var stream = File.OpenRead(jsonPath);
        var serializer = new DataContractJsonSerializer(typeof(LogReplayScenarioSet));
        var set = (LogReplayScenarioSet)serializer.ReadObject(stream);
        if (set == null)
        {
            throw new InvalidOperationException($"Failed to deserialize '{jsonPath}'.");
        }

        return set;
    }

    private static string FindLogPatternDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, "log_pattern");
            if (File.Exists(Path.Combine(candidate, "scenarios.json")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not find 'log_pattern/scenarios.json' above '{AppContext.BaseDirectory}'.");
    }
}
