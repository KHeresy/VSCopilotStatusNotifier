namespace CopilotStatusNotifier;

internal sealed class CopilotHistoryImporter
{
    private readonly Dictionary<string, int> _importedBySession = new(StringComparer.OrdinalIgnoreCase);

    public int TotalImported { get; private set; }

    public void Import(CopilotEvent copilotEvent, string sessionId)
    {
        if (copilotEvent == null)
        {
            return;
        }

        TotalImported++;
        if (!string.IsNullOrEmpty(sessionId))
        {
            _importedBySession.TryGetValue(sessionId, out var count);
            _importedBySession[sessionId] = count + 1;
        }
    }

    public int GetImportedCount(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return 0;
        }

        _importedBySession.TryGetValue(sessionId, out var count);
        return count;
    }

    public void ResetSession(string sessionId)
    {
        if (!string.IsNullOrEmpty(sessionId))
        {
            _importedBySession.Remove(sessionId);
        }
    }

    public void Reset()
    {
        _importedBySession.Clear();
        TotalImported = 0;
    }
}
