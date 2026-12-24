using System.Text.Json;
using System.Text.RegularExpressions;

namespace CopilotStatusNotifier;

internal sealed class CopilotEventParser
{
    private const string GuidPattern = @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex TimestampPrefixRegex = new(
        @"^\d{2}:\d{2}:\d{2}:\d{3}\s+",
        Options);

    private static readonly Regex SessionOpenedRegex = new(
        @"^\[CliBackend Information\] \[session-open\] session=(" + GuidPattern + @")\b",
        Options);

    private static readonly Regex HydratingSessionRegex = new(
        @"^\[CliBackend Information\] Hydrating listed session (" + GuidPattern + @")\.?",
        Options);

    private static readonly Regex RestoreResumingRegex = new(
        @"^\[CliBackend Information\] \[restore\] resuming existing session (" + GuidPattern + @")\b",
        Options);

    private static readonly Regex ReloadRegex = new(
        @"^\[CliBackend Information\] \[reload\].*replacing SDK session (" + GuidPattern + @")\b",
        Options);

    private static readonly Regex ReplayStartedRegex = new(
        @"^\[CliBackend Information\] \[restore\] replaying (\d+) persisted event\(s\) into the firehose\.",
        Options);

    private static readonly Regex SilentResumeRegex = new(
        @"^\[CliBackend Information\] \[restore\] silent resume of session (" + GuidPattern + @"); not replaying history\.",
        Options);

    private static readonly Regex RewindToRegex = new(
        @"^\[CliBackend Information\] Session snapshot rewind to (" + GuidPattern + @")\.?",
        Options);

    private static readonly Regex RewindRemovedRegex = new(
        @"^\[CliBackend Information\] Snapshot rewind removed (\d+) chat entries from boundary (" + GuidPattern + @")\.",
        Options);

    private static readonly Regex RestoreTruncatedRegex = new(
        @"^\[CliBackend Information\] Restore truncated (\d+) event\(s\)\. session=(" + GuidPattern + @")\b",
        Options);

    private static readonly Regex SendStartRegex = new(
        @"^\[CliBackend Information\] Send start\. session=(" + GuidPattern + @")\b",
        Options);

    private static readonly Regex SendCompleteRegex = new(
        @"^\[CliBackend Information\] Send complete\. session=(" + GuidPattern + @")\b",
        Options);

    private static readonly Regex SendFailedRegex = new(
        @"^\[CliBackend Information\] Send (?:failed|error)\. session=(" + GuidPattern + @")\b",
        Options);

    private static readonly Regex SessionAbortedRegex = new(
        @"^\[CliBackend Information\] Aborting session (" + GuidPattern + @")\. Send cancellation observed\.",
        Options);

    private static readonly Regex AbortObservedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] AbortEvent\b",
        Options);

    private static readonly Regex ToolStartRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ToolExecutionStart toolCallId=(\S+) name=(\S+)",
        Options);

    private static readonly Regex ToolExecutionArgsRegex = new(
        @"(?:^|\s)args=""(?<args>.*)""\s*$",
        Options);

    private static readonly Regex ToolCompleteRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ToolExecutionComplete toolCallId=(\S+) success=(True|False)\b",
        Options);

    private static readonly Regex QuestionsAskedRegex = new(
        @"^\[Conversations Information\] \[ask_question\] Questions asked for session (" + GuidPattern + @")\b",
        Options);

    private static readonly Regex AskQuestionCompleteRegex = new(
        @"^\[CliBackend Information\] (?:<< \[[^\]]*\] )?tool result: name=ask_question brokerCallId=(\S+)",
        Options);

    private static readonly Regex UserInputRequestedRegex = new(
        @"^\[CliBackend (?:Information|Error)\] << \[[^\]]*\] UserInputRequestedEvent\b",
        Options);

    // Shell, read, and url permissions never emit broker-confirm SURFACING/RESOLVED; the user
    // decision is only visible in the raw PermissionRequested/PermissionCompleted pair. Custom-tool
    // permissions are surfaced through broker-confirm and stay Envelope events here.
    private static readonly Regex RawPermissionRequestedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] PermissionRequested requestId=(\S+) kind=(\S+) toolCallId=(\S+)",
        Options);

    private static readonly Regex RawPermissionCompletedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] PermissionCompleted requestId=(\S+) result=(\S+)",
        Options);

    // Broker-confirm SURFACING/RESOLVED represent a user-facing wait for non-shell permissions.
    private static readonly Regex BrokerConfirmSurfacingRegex = new(
        @"^\[CliBackend Information\] \[broker-confirm\] SURFACING entry requestId=(\S+) tool=(\S+) brokerCallId=(\S+?)\.?$",
        Options);

    private static readonly Regex ConfirmationResolvedRegex = new(
        @"^\[CliBackend Information\] \[confirmation\] RESOLVED tool=(\S+) brokerCallId=(\S+) state=(\S+) source=(\S+) -> (\S+)",
        Options);

    private static readonly Regex ExitPlanModeRequestedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ExitPlanModeRequestedEvent\b",
        Options);

    private static readonly Regex ExitPlanModeCompletedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ExitPlanModeCompletedEvent\b",
        Options);

    private static readonly Regex ModelCallFailedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ModelCallFailureEvent\b",
        Options);

    private static readonly Regex AssistantTurnRetryRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] AssistantTurnRetryEvent\b",
        Options);

    private static readonly Regex ErrorObservedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ErrorEvent\b",
        Options);

    private static readonly Regex SessionStartRegex = new(
        @"^\[CliBackend (?:Information|Error)\] << \[[^\]]*\] SessionStartEvent\b",
        Options);

    private static readonly Regex SessionRewindRegex = new(
        @"^\[CliBackend (?:Information|Error)\] << \[[^\]]*\] SessionSnapshotRewindEvent\b",
        Options);

    private static readonly Regex SessionErrorRegex = new(
        @"^\[CliBackend (?:Information|Error)\] (?:<< \[[^\]]*\] )?(?:SDK )?SessionError(?:Event)?\b",
        Options);

    private static readonly Regex SdkSessionExceptionRegex = new(
        @"^\[CliBackend Warning\] SDK session exception:",
        Options);

    private static readonly Regex SessionIdleRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] SessionIdle\b",
        Options);

    private static readonly Regex AssistantIdleRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] AssistantIdleEvent\b",
        Options);

    private static readonly Regex EnvelopeRegex = new(
        @"^\[CliBackend (?:Information|Error)\] << \[(?<meta>[^\]]*)\](?<body>.*)$",
        Options);

    private static readonly Regex EnvelopeIdRegex = new(
        @"(?:^|\s)id=(?<value>[^\s]+)",
        Options);

    private static readonly Regex EnvelopeParentRegex = new(
        @"(?:^|\s)parent=(?<value>[^\s]+)",
        Options);

    // The type belongs to the event header. Scanning the whole body would also match
    // nested log text inside ToolShellOutput/ToolExecutionComplete payloads.
    private static readonly Regex EnvelopeTypeRegex = new(
        @"^\s*\S+\s+\(type=(?<value>[^)\s]+)\)",
        Options);

    private static readonly Regex BodyEventNameRegex = new(
        @"^\s*(?<name>\S+)",
        Options);

    public CopilotEvent ParseLine(string line, DateTimeOffset timestamp)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        var timestampPrefix = TimestampPrefixRegex.Match(line);
        if (timestampPrefix.Success)
        {
            line = line.Substring(timestampPrefix.Length);
        }

        Match match;

        if ((match = SessionOpenedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SessionOpened, timestamp, match.Groups[1].Value);
        }

        if ((match = HydratingSessionRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.HydratingSession, timestamp, match.Groups[1].Value);
        }

        if ((match = RestoreResumingRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.RestoreResuming, timestamp, match.Groups[1].Value);
        }

        if ((match = ReloadRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.Reload, timestamp, match.Groups[1].Value);
        }

        if ((match = ReplayStartedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForReplayStarted(timestamp, int.Parse(match.Groups[1].Value));
        }

        if ((match = SilentResumeRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SilentResume, timestamp, match.Groups[1].Value);
        }

        if ((match = RewindToRegex.Match(line)).Success)
        {
            return CopilotEvent.ForRewindBoundary(timestamp, match.Groups[1].Value);
        }

        if ((match = RewindRemovedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSnapshotRewindRemoved(
                timestamp,
                match.Groups[2].Value,
                int.Parse(match.Groups[1].Value));
        }

        if ((match = RestoreTruncatedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForRestoreTruncated(
                timestamp,
                match.Groups[2].Value,
                int.Parse(match.Groups[1].Value));
        }

        var envelope = ParseEnvelope(line);
        CopilotEvent Enrich(CopilotEvent copilotEvent)
        {
            if (copilotEvent != null && envelope != null)
            {
                copilotEvent.AttachEnvelope(envelope.Id, envelope.ParentId, envelope.EventName, envelope.IsEphemeral);
            }

            return copilotEvent;
        }

        if ((match = SendStartRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForSession(CopilotEventKind.SendStarted, timestamp, match.Groups[1].Value));
        }

        if ((match = SendCompleteRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForSession(CopilotEventKind.SendCompleted, timestamp, match.Groups[1].Value));
        }

        if ((match = SendFailedRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForSession(CopilotEventKind.SendFailed, timestamp, match.Groups[1].Value));
        }

        if ((match = SessionAbortedRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForSession(CopilotEventKind.SessionAborted, timestamp, match.Groups[1].Value));
        }

        if (AbortObservedRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.AbortObserved, timestamp));
        }

        if (SessionStartRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.SessionStart, timestamp));
        }

        if (SessionRewindRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.SessionRewind, timestamp));
        }

        if ((match = ToolStartRegex.Match(line)).Success)
        {
            var toolName = match.Groups[2].Value;
            var waitKind = toolName switch
            {
                "ask_question" => ToolWaitKind.Answer,
                "ask_user" => ToolWaitKind.Answer,
                "debugger_wait" when IsUserActionWait(line) => ToolWaitKind.UserAction,
                _ => ToolWaitKind.None,
            };
            return Enrich(CopilotEvent.ForToolStart(
                timestamp,
                match.Groups[1].Value,
                toolName,
                waitKind));
        }

        if ((match = ToolCompleteRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForToolComplete(
                timestamp,
                match.Groups[1].Value,
                string.Equals(match.Groups[2].Value, "True", StringComparison.Ordinal)));
        }

        if ((match = QuestionsAskedRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForQuestionsAsked(timestamp, match.Groups[1].Value));
        }

        if ((match = AskQuestionCompleteRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForAskQuestionComplete(timestamp, match.Groups[1].Value));
        }

        if (UserInputRequestedRegex.IsMatch(line) || IsUserInputRequested(envelope))
        {
            return Enrich(CopilotEvent.ForQuestionsAsked(timestamp, null));
        }

        if ((match = RawPermissionRequestedRegex.Match(line)).Success)
        {
            var permissionKind = match.Groups[2].Value;
            if (IsRawPermissionWaitKind(permissionKind))
            {
                return Enrich(CopilotEvent.ForPermissionRequest(
                    timestamp,
                    match.Groups[1].Value,
                    permissionKind,
                    match.Groups[3].Value));
            }

            return Enrich(CopilotEvent.ForEnvelope(timestamp));
        }

        if ((match = RawPermissionCompletedRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForPermissionComplete(
                timestamp,
                match.Groups[1].Value,
                match.Groups[2].Value));
        }

        if ((match = BrokerConfirmSurfacingRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForPermissionSurfaced(
                timestamp,
                match.Groups[3].Value,
                match.Groups[2].Value));
        }

        if ((match = ConfirmationResolvedRegex.Match(line)).Success)
        {
            return Enrich(CopilotEvent.ForPermissionComplete(
                timestamp,
                match.Groups[2].Value,
                match.Groups[5].Value,
                match.Groups[2].Value));
        }

        if (ExitPlanModeRequestedRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.ExitPlanModeRequested, timestamp));
        }

        if (ExitPlanModeCompletedRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.ExitPlanModeCompleted, timestamp));
        }

        if (ModelCallFailedRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, timestamp));
        }

        if (AssistantTurnRetryRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.AssistantTurnRetry, timestamp));
        }

        if (ErrorObservedRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.ErrorObserved, timestamp));
        }

        if (SessionErrorRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.SessionError, timestamp));
        }

        if (SdkSessionExceptionRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.SessionException, timestamp));
        }

        if (SessionIdleRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.SessionIdle, timestamp));
        }

        if (AssistantIdleRegex.IsMatch(line))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.AssistantIdle, timestamp));
        }

        if (envelope != null && IsProgressEvent(envelope.EventName, envelope.WireType))
        {
            return Enrich(CopilotEvent.Simple(CopilotEventKind.ActivityObserved, timestamp));
        }

        if (envelope != null)
        {
            return Enrich(CopilotEvent.ForEnvelope(timestamp));
        }

        return null;
    }

    private static bool IsUserActionWait(string line)
    {
        var argsMatch = ToolExecutionArgsRegex.Match(line);
        return argsMatch.Success && IsWaitUi(argsMatch.Groups["args"].Value);
    }

    private static bool IsWaitUi(string json)
    {
        if (TryParseWaitUi(json, out var isWaitUi))
        {
            return isWaitUi;
        }

        return TryGetEscapedJson(json, out var escapedJson) &&
               TryParseWaitUi(escapedJson, out isWaitUi) &&
               isWaitUi;
    }

    private static bool TryParseWaitUi(string json, out bool isWaitUi)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            isWaitUi = HasWaitUi(document.RootElement);
            return true;
        }
        catch (JsonException)
        {
            isWaitUi = false;
            return false;
        }
    }

    private static bool TryGetEscapedJson(string args, out string json)
    {
        try
        {
            using var document = JsonDocument.Parse("\"" + args + "\"");
            var value = document.RootElement.GetString();
            if (value == null)
            {
                json = string.Empty;
                return false;
            }

            json = value;
            return true;
        }
        catch (JsonException)
        {
            json = string.Empty;
            return false;
        }
    }

    private static bool HasWaitUi(JsonElement root)
        => root.ValueKind == JsonValueKind.Object &&
           root.TryGetProperty("waitMode", out var waitMode) &&
           waitMode.ValueKind == JsonValueKind.String &&
           string.Equals(waitMode.GetString(), "WaitUI", StringComparison.Ordinal);

    // WireType is parsed from the event header only, so payload text cannot spoof it.
    private static bool IsUserInputRequested(EnvelopeInfo envelope)
        => envelope != null &&
           (string.Equals(envelope.EventName, "UserInputRequestedEvent", StringComparison.Ordinal) ||
            string.Equals(envelope.WireType, "user_input.requested", StringComparison.Ordinal));

    private static bool IsRawPermissionWaitKind(string permissionKind)
        => string.Equals(permissionKind, "shell", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(permissionKind, "read", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(permissionKind, "url", StringComparison.OrdinalIgnoreCase);

    private static bool IsProgressEvent(string eventName, string wireType)
        => eventName is "ModelCallStartEvent" or
            "ModelCallFinishedEvent" or
            "AssistantTurnStart" or
            "AssistantTurnStartEvent" or
            "AssistantTurnEnd" or
            "AssistantTurnEndEvent" or
            "AssistantReasoningDelta" or
            "AssistantReasoningDeltaEvent" or
            "AssistantMessageStart" or
            "AssistantMessageStartEvent" or
            "AssistantMessageDelta" or
            "AssistantMessageDeltaEvent" or
            "AssistantMessage" or
            "AssistantMessageEvent" or
            "AssistantMessage(WHOLE)" or
            "ToolExecutionProgress" or
            "ToolExecutionProgressEvent" or
            "ToolExecutionPartialResult" or
            "ToolExecutionPartialResultEvent" or
            "ToolShellOutput" or
            "ToolShellOutputEvent" or
            "AssistantToolCallDelta" or
            "AssistantToolCallDeltaEvent" or
            "AssistantServerToolProgress" or
            "AssistantServerToolProgressEvent" or
            "AssistantStreamingDelta" or
            "AssistantStreamingDeltaEvent" or
            "AssistantUsage" or
            "AssistantUsageEvent" or
            "ModelCallFinalResult" or
            "ModelCallFinalResultEvent" ||
        wireType is "model.call_start" or
            "model.call_finished" or
            "model.call_final_result" or
            "assistant.turn_start" or
            "assistant.turn_end" or
            "assistant.reasoning_delta" or
            "assistant.message_start" or
            "assistant.message_delta" or
            "assistant.message" or
            "assistant.tool_call_delta" or
            "assistant.server_tool_progress" or
            "assistant.streaming_delta" or
            "assistant.usage" or
            "tool.execution_progress" or
            "tool.execution_partial_result" or
            "tool.shell_output";

    private static EnvelopeInfo ParseEnvelope(string line)
    {
        var envelopeMatch = EnvelopeRegex.Match(line);
        if (!envelopeMatch.Success)
        {
            return null;
        }

        var meta = envelopeMatch.Groups["meta"].Value;
        var idMatch = EnvelopeIdRegex.Match(meta);
        if (!idMatch.Success)
        {
            return null;
        }

        var parentMatch = EnvelopeParentRegex.Match(meta);
        var body = envelopeMatch.Groups["body"].Value;
        var nameMatch = BodyEventNameRegex.Match(body);
        var typeMatch = EnvelopeTypeRegex.Match(body);
        var isEphemeral = Regex.IsMatch(meta, @"(?:^|\s)ephemeral(?:\s|$)", Options);

        return new EnvelopeInfo(
            idMatch.Groups["value"].Value,
            parentMatch.Success ? parentMatch.Groups["value"].Value : "-",
            nameMatch.Success ? nameMatch.Groups["name"].Value.TrimEnd(':', ',') : null,
            typeMatch.Success ? typeMatch.Groups["value"].Value : null,
            isEphemeral);
    }

    private sealed class EnvelopeInfo
    {
        public EnvelopeInfo(string id, string parentId, string eventName, string wireType, bool isEphemeral)
        {
            Id = id;
            ParentId = parentId;
            EventName = eventName;
            WireType = wireType;
            IsEphemeral = isEphemeral;
        }

        public string Id { get; }
        public string ParentId { get; }
        public string EventName { get; }
        public string WireType { get; }
        public bool IsEphemeral { get; }
    }
}
