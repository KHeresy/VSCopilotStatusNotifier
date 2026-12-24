namespace CopilotStatusNotifier;

internal readonly struct CopilotAttributionResult
{
    private CopilotAttributionResult(string sessionId, string reason)
    {
        SessionId = sessionId;
        Reason = reason;
    }

    public string SessionId { get; }
    public string Reason { get; }
    public bool IsAttributed => !string.IsNullOrEmpty(SessionId);

    public static CopilotAttributionResult Attributed(string sessionId, string reason)
        => new(sessionId, reason);

    public static CopilotAttributionResult Quarantined(string reason)
        => new(null, reason);
}

internal sealed class CopilotEventIndex
{
    private const int MaxIndexedEvents = 100000;

    private readonly Dictionary<string, string> _eventParents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _eventSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _rootOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _toolCallSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _requestSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _eventOrder = new();

    public void RegisterEvent(string eventId, string parentId, string sessionId)
    {
        if (string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        if (!_eventParents.ContainsKey(eventId))
        {
            _eventOrder.Enqueue(eventId);
        }

        _eventParents[eventId] = parentId;
        _eventSessions[eventId] = sessionId;
        Trim();
    }

    public bool TryGetSessionForEvent(string eventId, out string sessionId)
    {
        sessionId = null;
        return !string.IsNullOrEmpty(eventId) && _eventSessions.TryGetValue(eventId, out sessionId);
    }

    public bool TryResolveParentChain(string parentId, out string sessionId, out string unresolvedRoot)
    {
        sessionId = null;
        unresolvedRoot = null;
        if (string.IsNullOrEmpty(parentId) || string.Equals(parentId, "-", StringComparison.Ordinal))
        {
            unresolvedRoot = parentId;
            return false;
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = parentId;
        while (!string.IsNullOrEmpty(current))
        {
            if (!visited.Add(current))
            {
                unresolvedRoot = current;
                return false;
            }

            if (_eventSessions.TryGetValue(current, out sessionId))
            {
                unresolvedRoot = null;
                return true;
            }

            if (_eventParents.TryGetValue(current, out var parent))
            {
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, "-", StringComparison.Ordinal))
                {
                    unresolvedRoot = current;
                    return false;
                }

                current = parent;
                continue;
            }

            unresolvedRoot = current;
            return false;
        }

        unresolvedRoot = parentId;
        return false;
    }

    public void RegisterRootOwner(string rootToken, string sessionId)
    {
        if (string.IsNullOrEmpty(rootToken) || string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        _rootOwners[rootToken] = sessionId;
    }

    public bool TryGetRootOwner(string rootToken, out string sessionId)
    {
        sessionId = null;
        return !string.IsNullOrEmpty(rootToken) && _rootOwners.TryGetValue(rootToken, out sessionId);
    }

    public void RegisterToolCall(string toolCallId, string sessionId)
        => RegisterOwner(_toolCallSessions, toolCallId, sessionId);

    public bool TryGetToolCallSession(string toolCallId, out string sessionId)
        => TryGetSingleOwner(_toolCallSessions, toolCallId, out sessionId);

    public void RemoveToolCall(string toolCallId, string sessionId)
        => RemoveOwner(_toolCallSessions, toolCallId, sessionId);

    public void RegisterRequest(string requestId, string sessionId)
        => RegisterOwner(_requestSessions, requestId, sessionId);

    public bool TryGetRequestSession(string requestId, out string sessionId)
        => TryGetSingleOwner(_requestSessions, requestId, out sessionId);

    public void RemoveRequest(string requestId, string sessionId)
        => RemoveOwner(_requestSessions, requestId, sessionId);

    public void RemoveSessionMappings(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        RemoveSessionOwners(_toolCallSessions, sessionId);
        RemoveSessionOwners(_requestSessions, sessionId);
    }

    private static void RegisterOwner(Dictionary<string, HashSet<string>> index, string id, string sessionId)
    {
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        if (!index.TryGetValue(id, out var owners))
        {
            owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            index.Add(id, owners);
        }

        owners.Add(sessionId);
    }

    private static bool TryGetSingleOwner(Dictionary<string, HashSet<string>> index, string id, out string sessionId)
    {
        sessionId = null;
        if (string.IsNullOrEmpty(id) || !index.TryGetValue(id, out var owners) || owners.Count != 1)
        {
            return false;
        }

        sessionId = owners.First();
        return true;
    }

    private static void RemoveOwner(Dictionary<string, HashSet<string>> index, string id, string sessionId)
    {
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(sessionId) || !index.TryGetValue(id, out var owners))
        {
            return;
        }

        owners.Remove(sessionId);
        if (owners.Count == 0)
        {
            index.Remove(id);
        }
    }

    private static void RemoveSessionOwners(Dictionary<string, HashSet<string>> index, string sessionId)
    {
        foreach (var id in index.Where(pair => pair.Value.Contains(sessionId)).Select(pair => pair.Key).ToArray())
        {
            RemoveOwner(index, id, sessionId);
        }
    }

    public void Clear()
    {
        _eventParents.Clear();
        _eventSessions.Clear();
        _rootOwners.Clear();
        _toolCallSessions.Clear();
        _requestSessions.Clear();
        _eventOrder.Clear();
    }

    private void Trim()
    {
        while (_eventOrder.Count > MaxIndexedEvents)
        {
            var oldEventId = _eventOrder.Dequeue();
            _eventParents.Remove(oldEventId);
            _eventSessions.Remove(oldEventId);
        }
    }
}

internal sealed class CopilotAttributionResolver
{
    private readonly CopilotEventIndex _index = new();
    private string _rootContextSession;

    public CopilotEventIndex Index => _index;
    public string RootContextSession => _rootContextSession;

    public void SetRootContext(string sessionId)
    {
        if (!string.IsNullOrEmpty(sessionId))
        {
            _rootContextSession = sessionId;
        }
    }

    public CopilotAttributionResult Resolve(
        CopilotEvent copilotEvent,
        IReadOnlyList<string> activeSessionIds,
        CopilotEventIndex workIndex = null)
    {
        if (copilotEvent == null)
        {
            return CopilotAttributionResult.Quarantined("missing event");
        }

        workIndex ??= _index;
        if (!string.IsNullOrEmpty(copilotEvent.SessionId))
        {
            RegisterAttribution(copilotEvent, copilotEvent.SessionId);
            return CopilotAttributionResult.Attributed(copilotEvent.SessionId, "explicit session");
        }

        string sessionId = null;
        string reason = null;

        if (copilotEvent.HasEnvelope)
        {
            if (_index.TryGetSessionForEvent(copilotEvent.EventId, out var knownSession))
            {
                sessionId = knownSession;
                reason = "event index";
            }

            if (sessionId == null && !string.IsNullOrEmpty(copilotEvent.ParentId))
            {
                if (string.Equals(copilotEvent.ParentId, "-", StringComparison.Ordinal))
                {
                    if (!string.IsNullOrEmpty(_rootContextSession))
                    {
                        _index.RegisterRootOwner(copilotEvent.EventId, _rootContextSession);
                        sessionId = _rootContextSession;
                        reason = "root context";
                    }
                }
                else if (_index.TryResolveParentChain(copilotEvent.ParentId, out var chainSession, out var rootToken))
                {
                    sessionId = chainSession;
                    reason = "parent chain";
                }
                else if (!string.IsNullOrEmpty(rootToken))
                {
                    if (_index.TryGetRootOwner(rootToken, out var rootOwner))
                    {
                        sessionId = rootOwner;
                        reason = "root owner";
                    }
                    else if (!string.IsNullOrEmpty(_rootContextSession))
                    {
                        _index.RegisterRootOwner(rootToken, _rootContextSession);
                        sessionId = _rootContextSession;
                        reason = "root context";
                    }
                }
            }
        }

        if (sessionId == null &&
            !string.IsNullOrEmpty(copilotEvent.ToolCallId) &&
            workIndex.TryGetToolCallSession(copilotEvent.ToolCallId, out var toolSession))
        {
            sessionId = toolSession;
            reason = "tool call mapping";
        }

        if (sessionId == null &&
            !string.IsNullOrEmpty(copilotEvent.RequestId) &&
            workIndex.TryGetRequestSession(copilotEvent.RequestId, out var requestSession))
        {
            sessionId = requestSession;
            reason = "request mapping";
        }

        if (sessionId == null &&
            !copilotEvent.HasEnvelope &&
            activeSessionIds != null &&
            activeSessionIds.Count == 1)
        {
            sessionId = activeSessionIds[0];
            reason = "single active session";
        }

        if (sessionId == null)
        {
            if (copilotEvent.HasEnvelope)
            {
                return CopilotAttributionResult.Quarantined(
                    string.IsNullOrEmpty(_rootContextSession)
                        ? "unresolved event chain without session context"
                        : "unresolved event chain");
            }

            if (activeSessionIds == null || activeSessionIds.Count == 0)
            {
                return CopilotAttributionResult.Quarantined("no active session");
            }

            return CopilotAttributionResult.Quarantined("multiple active sessions");
        }

        RegisterAttribution(copilotEvent, sessionId);
        return CopilotAttributionResult.Attributed(sessionId, reason);
    }

    public void Reset()
    {
        _index.Clear();
        _rootContextSession = null;
    }

    private void RegisterAttribution(CopilotEvent copilotEvent, string sessionId)
    {
        if (copilotEvent.HasEnvelope)
        {
            _index.RegisterEvent(copilotEvent.EventId, copilotEvent.ParentId, sessionId);
            if (string.Equals(copilotEvent.ParentId, "-", StringComparison.Ordinal))
            {
                _index.RegisterRootOwner(copilotEvent.EventId, sessionId);
            }
        }
    }
}
