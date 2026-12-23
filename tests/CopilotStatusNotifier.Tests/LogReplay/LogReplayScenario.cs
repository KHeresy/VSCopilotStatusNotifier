using System.Runtime.Serialization;

namespace CopilotStatusNotifier.Tests.LogReplay;

[DataContract]
public sealed class LogReplayScenarioSet
{
    [DataMember(Name = "version")]
    public int Version { get; set; }

    [DataMember(Name = "defaults")]
    public LogReplayDefaults Defaults { get; set; }

    [DataMember(Name = "scenarios")]
    public List<LogReplayScenario> Scenarios { get; set; }
}

[DataContract]
public sealed class LogReplayDefaults
{
    [DataMember(Name = "baseDate")]
    public string BaseDate { get; set; }

    [DataMember(Name = "pollIntervalMs")]
    public int PollIntervalMs { get; set; }

    [DataMember(Name = "isForeground")]
    public bool IsForeground { get; set; }

    [DataMember(Name = "tailSimulationMs")]
    public int TailSimulationMs { get; set; }
}

[DataContract]
public sealed class LogReplayScenario
{
    [DataMember(Name = "id")]
    public string Id { get; set; }

    [DataMember(Name = "logFile")]
    public string LogFile { get; set; }

    [DataMember(Name = "sourceLogFile")]
    public string SourceLogFile { get; set; }

    [DataMember(Name = "description")]
    public string Description { get; set; }

    [DataMember(Name = "expectedTransitions")]
    public List<LogReplayExpectedTransition> ExpectedTransitions { get; set; }

    [DataMember(Name = "forbiddenActivities")]
    public List<string> ForbiddenActivities { get; set; }

    [DataMember(Name = "expectedDiagnostics")]
    public List<LogReplayExpectedDiagnostic> ExpectedDiagnostics { get; set; }

    [DataMember(Name = "tailSimulationMs")]
    public int? TailSimulationMs { get; set; }

    [DataMember(Name = "perSession")]
    public List<LogReplayExpectedSession> PerSession { get; set; }

    [DataMember(Name = "expectedHistoryImportedCount")]
    public int? ExpectedHistoryImportedCount { get; set; }

    [DataMember(Name = "expectedReplayImportedCount")]
    public int? ExpectedReplayImportedCount { get; set; }

    [DataMember(Name = "expectedQuarantinedCount")]
    public int? ExpectedQuarantinedCount { get; set; }

    [DataMember(Name = "notes")]
    public string Notes { get; set; }
}

[DataContract]
public sealed class LogReplayExpectedTransition
{
    [DataMember(Name = "activity")]
    public string Activity { get; set; }

    [DataMember(Name = "withinMs")]
    public int? WithinMs { get; set; }
}

[DataContract]
public sealed class LogReplayExpectedDiagnostic
{
    [DataMember(Name = "area")]
    public string Area { get; set; }

    [DataMember(Name = "messageContains")]
    public string MessageContains { get; set; }
}

[DataContract]
public sealed class LogReplayExpectedSession
{
    [DataMember(Name = "sessionId")]
    public string SessionId { get; set; }

    [DataMember(Name = "terminalOutcome")]
    public string TerminalOutcome { get; set; }
}
