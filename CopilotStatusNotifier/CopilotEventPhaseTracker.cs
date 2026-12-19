namespace CopilotStatusNotifier;

internal enum CopilotEventPhase
{
    Live,
    Replay,
}

internal sealed class CopilotEventPhaseTracker
{
    public CopilotEventPhase Phase { get; private set; } = CopilotEventPhase.Live;
    public string ReplaySessionId { get; private set; }
    public int RemainingReplayEvents { get; private set; }
    public bool IsReplaying => Phase == CopilotEventPhase.Replay;

    public void StartReplay(string sessionId, int expectedEventCount)
    {
        Phase = CopilotEventPhase.Replay;
        ReplaySessionId = sessionId;
        RemainingReplayEvents = Math.Max(0, expectedEventCount);
    }

    public void EndReplay()
    {
        Phase = CopilotEventPhase.Live;
        ReplaySessionId = null;
        RemainingReplayEvents = 0;
    }

    public static bool IsPersistedReplayEvent(CopilotEvent copilotEvent)
        => copilotEvent != null &&
           copilotEvent.HasEnvelope &&
           !copilotEvent.IsEphemeral &&
           copilotEvent.Kind != CopilotEventKind.SessionStart;

    public bool ConsumePersistedReplayEvent()
    {
        if (RemainingReplayEvents > 0)
        {
            RemainingReplayEvents--;
        }

        return RemainingReplayEvents <= 0;
    }

    public void Reset()
    {
        EndReplay();
    }
}
