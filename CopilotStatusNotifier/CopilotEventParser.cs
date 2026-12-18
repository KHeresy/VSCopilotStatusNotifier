using System.Text.RegularExpressions;

namespace CopilotStatusNotifier;

internal sealed class CopilotEventParser
{
    private const string GuidPattern = @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;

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

    private static readonly Regex ToolCompleteRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] ToolExecutionComplete toolCallId=(\S+) success=(True|False)\b",
        Options);

    private static readonly Regex QuestionsAskedRegex = new(
        @"^\[Conversations Information\] \[ask_question\] Questions asked for session (" + GuidPattern + @")\b",
        Options);

    private static readonly Regex AskQuestionCompleteRegex = new(
        @"^\[CliBackend Information\] (?:<< \[[^\]]*\] )?tool result: name=ask_question brokerCallId=(\S+)",
        Options);

    private static readonly Regex PermissionRequestedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] PermissionRequested requestId=(\S+) kind=(\S+) toolCallId=(\S+)",
        Options);

    private static readonly Regex PermissionCompletedRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] PermissionCompleted requestId=(\S+) result=(\S+)",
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

    private static readonly Regex SessionErrorRegex = new(
        @"^\[CliBackend (?:Information|Error)\] (?:<< \[[^\]]*\] )?(?:SDK )?SessionError(?:Event)?\b",
        Options);

    private static readonly Regex SessionIdleRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] SessionIdle\b",
        Options);

    private static readonly Regex AssistantIdleRegex = new(
        @"^\[CliBackend Information\] << \[[^\]]*\] AssistantIdleEvent\b",
        Options);

    public CopilotEvent ParseLine(string line, DateTimeOffset timestamp)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        Match match;

        if ((match = SendStartRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SendStarted, timestamp, match.Groups[1].Value);
        }

        if ((match = SendCompleteRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SendCompleted, timestamp, match.Groups[1].Value);
        }

        if ((match = SendFailedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SendFailed, timestamp, match.Groups[1].Value);
        }

        if ((match = SessionAbortedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForSession(CopilotEventKind.SessionAborted, timestamp, match.Groups[1].Value);
        }

        if (AbortObservedRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.AbortObserved, timestamp);
        }

        if ((match = ToolStartRegex.Match(line)).Success)
        {
            return CopilotEvent.ForToolStart(timestamp, match.Groups[1].Value, match.Groups[2].Value);
        }

        if ((match = ToolCompleteRegex.Match(line)).Success)
        {
            return CopilotEvent.ForToolComplete(
                timestamp,
                match.Groups[1].Value,
                string.Equals(match.Groups[2].Value, "True", StringComparison.Ordinal));
        }

        if ((match = QuestionsAskedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForQuestionsAsked(timestamp, match.Groups[1].Value);
        }

        if ((match = AskQuestionCompleteRegex.Match(line)).Success)
        {
            return CopilotEvent.ForAskQuestionComplete(timestamp, match.Groups[1].Value);
        }

        if ((match = PermissionRequestedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForPermissionRequest(
                timestamp,
                match.Groups[1].Value,
                match.Groups[2].Value,
                match.Groups[3].Value);
        }

        if ((match = PermissionCompletedRegex.Match(line)).Success)
        {
            return CopilotEvent.ForPermissionComplete(timestamp, match.Groups[1].Value, match.Groups[2].Value);
        }

        if (ExitPlanModeRequestedRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.ExitPlanModeRequested, timestamp);
        }

        if (ExitPlanModeCompletedRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.ExitPlanModeCompleted, timestamp);
        }

        if (ModelCallFailedRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.ModelCallFailed, timestamp);
        }

        if (AssistantTurnRetryRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.AssistantTurnRetry, timestamp);
        }

        if (ErrorObservedRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.ErrorObserved, timestamp);
        }

        if (SessionErrorRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.SessionError, timestamp);
        }

        if (SessionIdleRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.SessionIdle, timestamp);
        }

        if (AssistantIdleRegex.IsMatch(line))
        {
            return CopilotEvent.Simple(CopilotEventKind.AssistantIdle, timestamp);
        }

        return null;
    }
}