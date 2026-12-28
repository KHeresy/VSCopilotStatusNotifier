using System.Collections.Concurrent;
using System.Text.Json;

namespace CopilotApiProbe;

internal sealed class ProbeJournal : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private readonly BlockingCollection<string> _queue = new();
    private readonly Thread _writerThread;
    private readonly StreamWriter _writer;
    private readonly ProbeLog _log;
    private long _sequence;
    private volatile bool _paused;
    private string _scenario = "unspecified";
    private bool _disposed;

    public ProbeJournal(ProbeLog log)
    {
        _log = log;
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CopilotApiProbe");
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, $"journal-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl");
        _writer = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true,
        };
        _writerThread = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "CopilotApiProbe.Journal",
        };
        _writerThread.Start();
        Write("journal.started", new Dictionary<string, object?> { ["path"] = FilePath });
    }

    public string FilePath { get; }

    public string Scenario => _scenario;

    public bool IsPaused => _paused;

    public void SetScenario(string scenario)
    {
        _scenario = string.IsNullOrWhiteSpace(scenario) ? "unspecified" : scenario.Trim();
        Write("scenario.set", new Dictionary<string, object?> { ["scenario"] = _scenario });
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        if (paused)
        {
            Write("journal.pause", new Dictionary<string, object?> { ["paused"] = true });
        }

        _paused = paused;

        if (!paused)
        {
            Write("journal.pause", new Dictionary<string, object?> { ["paused"] = false });
        }
    }

    public void Write(string eventName, object? data = null)
    {
        if (_disposed || _paused)
        {
            return;
        }

        try
        {
            var record = new Dictionary<string, object?>
            {
                ["ts"] = DateTimeOffset.Now.ToString("O"),
                ["seq"] = Interlocked.Increment(ref _sequence),
                ["event"] = eventName,
                ["scenario"] = _scenario,
                ["thread"] = Environment.CurrentManagedThreadId,
                ["data"] = data,
            };
            _queue.Add(JsonSerializer.Serialize(record, JsonOptions));
        }
        catch (Exception ex)
        {
            _log.WriteLine($"Journal write failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void WriterLoop()
    {
        try
        {
            foreach (var line in _queue.GetConsumingEnumerable())
            {
                _writer.WriteLine(line);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _queue.CompleteAdding();
        }
        catch
        {
        }

        try
        {
            _writerThread.Join(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }

        try
        {
            _writer.Dispose();
        }
        catch
        {
        }

        _queue.Dispose();
    }
}