using System.Security.Cryptography;
using System.Text;

namespace CopilotStatusNotifier;

// Shadow-only reducer and de-identified diagnostics. It never publishes
// transitions, notifications, or overlay state.
internal sealed class CopilotShadowDiagnostics : IDisposable
{
    private readonly ICopilotStateCore _stateCore;
    private readonly ICopilotClock _clock;
    private readonly Action<string, string> _log;
    private readonly bool _ownsStateCore;
    private string _lastComparisonKey;
    private bool _lastWasMismatch;
    private bool _disposed;

    public CopilotShadowDiagnostics(
        ICopilotStateCore stateCore,
        ICopilotClock clock = null,
        Action<string, string> log = null,
        bool ownsStateCore = true)
    {
        _stateCore = stateCore ?? throw new ArgumentNullException(nameof(stateCore));
        _clock = clock ?? SystemCopilotClock.Instance;
        _log = log;
        _ownsStateCore = ownsStateCore;
    }

    public int EventCount { get; private set; }
    public int MismatchCount { get; private set; }
    public int TerminalCount { get; private set; }
    public string LastComparison { get; private set; }

    public void ProcessEvents(
        IReadOnlyList<CopilotEvent> events,
        bool isForeground,
        DateTimeOffset now,
        CopilotStatusNotifierSnapshot primarySnapshot)
    {
        if (_disposed || events == null)
        {
            return;
        }

        foreach (var copilotEvent in events)
        {
            EventCount++;
            try
            {
                Log("ShadowEvent", Describe(copilotEvent));
                var transition = _stateCore.Process(
                    CopilotStateCoreEventAdapter.FromCopilotEvent(copilotEvent, isForeground));
                CaptureOutputs(transition);
            }
            catch (Exception ex)
            {
                Log("ShadowError", $"area=event; type={ex.GetType().Name}");
            }
        }

        try
        {
            Compare(primarySnapshot, now);
        }
        catch (Exception ex)
        {
            Log("ShadowError", $"area=compare; type={ex.GetType().Name}");
        }
    }

    public void Tick(
        DateTimeOffset now,
        bool isForeground,
        CopilotStatusNotifierSnapshot primarySnapshot)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var transition = _stateCore.Tick(new CopilotStateCoreTick(now, isForeground));
            CaptureOutputs(transition);
        }
        catch (Exception ex)
        {
            Log("ShadowError", $"area=tick; type={ex.GetType().Name}");
        }

        try
        {
            Compare(primarySnapshot, now);
        }
        catch (Exception ex)
        {
            Log("ShadowError", $"area=compare; type={ex.GetType().Name}");
        }
    }

    public void Reset()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _stateCore.Reset();
        }
        catch (Exception ex)
        {
            Log("ShadowError", $"area=reset; type={ex.GetType().Name}");
        }

        _lastComparisonKey = null;
        _lastWasMismatch = false;
        LastComparison = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsStateCore)
        {
            _stateCore.Dispose();
        }
    }

    public void AcknowledgeTerminal(DateTimeOffset now, TimeSpan minimumAge)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _stateCore.AcknowledgeTerminal(now, minimumAge);
        }
        catch (Exception ex)
        {
            Log("ShadowError", $"area=acknowledge; type={ex.GetType().Name}");
        }
    }

    internal static string Describe(CopilotEvent copilotEvent)
    {
        if (copilotEvent == null)
        {
            return "kind=null";
        }

        var session = HashId(copilotEvent.SessionId);
        return copilotEvent.Kind switch
        {
            CopilotEventKind.SendStarted => $"kind=RespondingStarted; session={session}",
            CopilotEventKind.SessionIdle => $"kind=RespondingStopped; session={session}",
            CopilotEventKind.ActivityObserved => $"kind=ActivityObserved; session={session}",
            CopilotEventKind.SendCompleted => $"kind=ResponseCompleted; session={session}",
            CopilotEventKind.ErrorObserved => $"kind=ErrorObserved; session={session}",
            CopilotEventKind.AbortObserved => $"kind=AbortObserved; session={session}",
            CopilotEventKind.SessionAborted => $"kind=SessionAborted; session={session}",
            CopilotEventKind.SessionOpened => $"kind=SessionObserved; session={session}",
            CopilotEventKind.ToolStarted => $"kind=ToolStarted; session={session}; wait={copilotEvent.Tool.WaitKind}",
            CopilotEventKind.ToolCompleted => $"kind=ToolCompleted; session={session}; success={copilotEvent.Success}",
            CopilotEventKind.PermissionRequested => $"kind=PermissionRequested; session={session}",
            CopilotEventKind.PermissionCompleted => $"kind=PermissionCompleted; session={session}; result={copilotEvent.Result}",
            CopilotEventKind.QuestionsAsked => $"kind=UserInputRequested; session={session}",
            CopilotEventKind.AskQuestionCompleted => $"kind=UserInputCompleted; session={session}",
            _ => $"kind={copilotEvent.Kind}; session={session}",
        };
    }

    internal static string HashId(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "-";
        }

        using (var sha256 = SHA256.Create())
        {
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
            return BitConverter.ToString(bytes, 0, 4).Replace("-", "").ToLowerInvariant();
        }
    }

    private void CaptureOutputs(CopilotStateCoreTransition transition)
    {
        if (transition == null)
        {
            return;
        }

        foreach (var output in transition.Outputs)
        {
            if (output.Kind != CopilotStateCoreOutputKind.TerminalReached || output.Terminal == null)
            {
                continue;
            }

            TerminalCount++;
            Log(
                "ShadowTerminal",
                $"outcome={output.Terminal.Outcome}; session={HashId(output.Terminal.SessionId)}");
        }
    }

    private void Compare(
        CopilotStatusNotifierSnapshot primarySnapshot,
        DateTimeOffset now)
    {
        if (primarySnapshot == null)
        {
            return;
        }

        var shadowSnapshot = _stateCore.GetSnapshot(now);
        var key = $"primary={primarySnapshot.Activity}/{primarySnapshot.ActiveSessionCount}/{primarySnapshot.HasUnacknowledgedTerminal}; "
            + $"shadow={shadowSnapshot.Activity}/{shadowSnapshot.ActiveSessionCount}/{shadowSnapshot.HasUnacknowledgedTerminal}";
        if (string.Equals(key, _lastComparisonKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastComparisonKey = key;
        LastComparison = key;
        var isMatch =
            primarySnapshot.Activity == shadowSnapshot.Activity &&
            primarySnapshot.ActiveSessionCount == shadowSnapshot.ActiveSessionCount &&
            primarySnapshot.HasUnacknowledgedTerminal == shadowSnapshot.HasUnacknowledgedTerminal;
        if (isMatch)
        {
            if (_lastWasMismatch)
            {
                Log("ShadowDiffResolved", key);
            }

            _lastWasMismatch = false;
            return;
        }

        MismatchCount++;
        _lastWasMismatch = true;
        Log("ShadowDiff", key);
    }

    private void Log(string area, string message)
    {
        try
        {
            _log?.Invoke(area, message);
        }
        catch
        {
        }
    }
}