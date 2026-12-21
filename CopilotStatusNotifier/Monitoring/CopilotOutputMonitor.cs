using System.Runtime.InteropServices;
using System.Text;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace CopilotStatusNotifier;

internal sealed class CopilotEventsReceivedEventArgs : EventArgs
{
    public CopilotEventsReceivedEventArgs(IReadOnlyList<CopilotEvent> events)
    {
        Events = events;
    }

    public IReadOnlyList<CopilotEvent> Events { get; }
}

internal sealed class CopilotOutputMonitor
{
    public const string CopilotPaneName = "GitHub Copilot";
    private const int MaxCharsPerPoll = 128 * 1024;
    private const int MaxLineLength = 4096;
    private const int FirstOffset = 1;

    private readonly DTE2 _dte;
    private readonly CopilotStatusNotifierLog _log;
    private readonly ICopilotClock _clock;
    private readonly CopilotEventParser _parser = new();
    private readonly StringBuilder _lineBuffer = new();
    private OutputWindowPane _pane;
    private TextDocument _textDocument;
    private int _nextOffset;
    private bool _isAttached;
    private bool _isDiscardingLongLine;
    private bool _availabilityKnown;
    private bool _isAvailable;

    public CopilotOutputMonitor(DTE2 dte, CopilotStatusNotifierLog log = null, ICopilotClock clock = null)
    {
        _dte = dte;
        _log = log;
        _clock = clock ?? SystemCopilotClock.Instance;
    }

    public event EventHandler<CopilotEventsReceivedEventArgs> EventsReceived;
    public event EventHandler SourceReset;
    public event EventHandler SourceAvailable;
    public event EventHandler SourceUnavailable;

    public bool IsAttached => _isAttached;

    public void Poll()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        List<CopilotEvent> events = null;
        CopilotSourceStatus? status = null;
        try
        {
            if (TryEnsureAttached(out status))
            {
                var endOffset = _textDocument.EndPoint.AbsoluteCharOffset;
                if (endOffset < _nextOffset)
                {
                    ResetReader();
                    status = CopilotSourceStatus.Reset;
                }
                else if (endOffset > _nextOffset)
                {
                    var readEnd = Math.Min(endOffset, _nextOffset + MaxCharsPerPoll);
                    var startPoint = _textDocument.StartPoint.CreateEditPoint();
                    startPoint.MoveToAbsoluteOffset(_nextOffset);
                    var endPoint = _textDocument.StartPoint.CreateEditPoint();
                    endPoint.MoveToAbsoluteOffset(readEnd);

                    var text = startPoint.GetText(endPoint);
                    _nextOffset = readEnd;

                    events = ParseText(text, _clock.Now);
                }
            }
        }
        catch (COMException ex)
        {
            status = HandlePollError(ex);
        }
        catch (InvalidCastException ex)
        {
            status = HandlePollError(ex);
        }
        catch (ArgumentException ex)
        {
            status = HandlePollError(ex);
        }

        // Source callbacks are outside the I/O exception boundary. A subscriber
        // failure must not turn a healthy Output pane into an unavailable source.
        if (status.HasValue)
        {
            PublishStatus(status.Value);
        }

        if (events == null || events.Count == 0)
        {
            return;
        }

        PublishEvents(events);
    }

    private CopilotSourceStatus? HandlePollError(Exception exception)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_isAttached || !_availabilityKnown)
        {
            _log?.Error("Copilot Output polling", exception);
        }

        return MarkUnavailable();
    }

    public void Reset()
    {
        _pane = null;
        _textDocument = null;
        _isAttached = false;
        _availabilityKnown = false;
        _isAvailable = false;
        ResetReader();
    }

    private bool TryEnsureAttached(out CopilotSourceStatus? status)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        status = null;

        if (_isAttached && _pane != null && _textDocument != null)
        {
            return true;
        }

        var outputWindow = _dte.ToolWindows.OutputWindow;
        OutputWindowPane copilotPane = null;

        foreach (OutputWindowPane pane in outputWindow.OutputWindowPanes)
        {
            if (string.Equals(pane.Name, CopilotPaneName, StringComparison.OrdinalIgnoreCase))
            {
                copilotPane = pane;
                break;
            }
        }

        if (copilotPane == null)
        {
            status = MarkUnavailable();
            return false;
        }

        var textDocument = copilotPane.TextDocument;
        if (textDocument == null)
        {
            status = MarkUnavailable();
            return false;
        }

        _pane = copilotPane;
        _textDocument = textDocument;
        _nextOffset = textDocument.EndPoint.AbsoluteCharOffset;
        _lineBuffer.Clear();
        _isDiscardingLongLine = false;
        _isAttached = true;

        if (!_availabilityKnown || !_isAvailable)
        {
            _availabilityKnown = true;
            _isAvailable = true;
            status = CopilotSourceStatus.Available;
        }

        return true;
    }

    private CopilotSourceStatus? MarkUnavailable()
    {
        var wasAvailable = _isAttached || (_availabilityKnown && _isAvailable);
        _pane = null;
        _textDocument = null;
        _isAttached = false;
        ResetReader();

        if (!_availabilityKnown || wasAvailable)
        {
            _availabilityKnown = true;
            _isAvailable = false;
            return CopilotSourceStatus.Unavailable;
        }

        return null;
    }

    private void ResetReader()
    {
        _nextOffset = FirstOffset;
        _lineBuffer.Clear();
        _isDiscardingLongLine = false;
    }

    private void PublishStatus(CopilotSourceStatus status)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        EventHandler handlers;
        string area;
        switch (status)
        {
            case CopilotSourceStatus.Available:
                handlers = SourceAvailable;
                area = "Copilot Output available dispatch";
                break;
            case CopilotSourceStatus.Reset:
                handlers = SourceReset;
                area = "Copilot Output reset dispatch";
                break;
            case CopilotSourceStatus.Unavailable:
                handlers = SourceUnavailable;
                area = "Copilot Output unavailable dispatch";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        if (handlers == null)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                _log?.Error(area, ex);
            }
        }
    }

    private void PublishEvents(IReadOnlyList<CopilotEvent> events)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var handlers = EventsReceived;
        if (handlers == null)
        {
            return;
        }

        var args = new CopilotEventsReceivedEventArgs(events);
        foreach (EventHandler<CopilotEventsReceivedEventArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                // Subscriber failures are not Output source failures.
                _log?.Error("Copilot Output event dispatch", ex);
            }
        }
    }

    private List<CopilotEvent> ParseText(string text, DateTimeOffset timestamp)
    {
        var events = new List<CopilotEvent>();
        var index = 0;

        while (index < text.Length)
        {
            var current = text[index];
            if (current == '\r' || current == '\n')
            {
                if (current == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                if (_isDiscardingLongLine)
                {
                    _isDiscardingLongLine = false;
                    _lineBuffer.Clear();
                }
                else if (_lineBuffer.Length > 0)
                {
                    var line = _lineBuffer.ToString();
                    _lineBuffer.Clear();
                    var copilotEvent = _parser.ParseLine(line, timestamp);
                    if (copilotEvent != null)
                    {
                        events.Add(copilotEvent);
                    }
                }

                index++;
                continue;
            }

            if (!_isDiscardingLongLine)
            {
                if (_lineBuffer.Length < MaxLineLength)
                {
                    _lineBuffer.Append(current);
                }
                else
                {
                    _lineBuffer.Clear();
                    _isDiscardingLongLine = true;
                }
            }

            index++;
        }

        return events;
    }
}