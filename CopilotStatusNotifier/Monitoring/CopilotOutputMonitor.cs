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
    private const int ReadAnchorLength = 256;

    private readonly DTE2 _dte;
    private readonly CopilotStatusNotifierLog _log;
    private readonly ICopilotClock _clock;
    private readonly CopilotEventParser _parser = new();
    private readonly StringBuilder _lineBuffer = new();
    private OutputWindowPane _pane;
    private TextDocument _textDocument;
    private int _nextOffset;
    private int _readAnchorStartOffset;
    private int _readAnchorEndOffset;
    private ulong _readAnchorHash;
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
                // Clearing and rewriting the pane between polls need not shrink its end offset.
                if (endOffset < _nextOffset || !ReadAnchorMatches())
                {
                    ResetReader();
                    status = CopilotSourceStatus.Reset;
                }
                else if (endOffset > _nextOffset)
                {
                    var readEnd = Math.Min(endOffset, _nextOffset + MaxCharsPerPoll);
                    var text = ReadText(_textDocument, _nextOffset, readEnd);
                    CaptureReadAnchor(_textDocument, readEnd);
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
        CaptureReadAnchor(textDocument, _nextOffset);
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
        _readAnchorStartOffset = 0;
        _readAnchorEndOffset = 0;
        _readAnchorHash = 0;
        _lineBuffer.Clear();
        _isDiscardingLongLine = false;
    }

    private string ReadText(TextDocument textDocument, int startOffset, int endOffset)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var startPoint = textDocument.StartPoint.CreateEditPoint();
        startPoint.MoveToAbsoluteOffset(startOffset);
        var endPoint = textDocument.StartPoint.CreateEditPoint();
        endPoint.MoveToAbsoluteOffset(endOffset);
        return startPoint.GetText(endPoint);
    }

    private void CaptureReadAnchor(TextDocument textDocument, int endOffset)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        // DTE offsets count a newline sequence as one position; string.Length does not.
        var startOffset = Math.Max(FirstOffset, endOffset - ReadAnchorLength);
        if (startOffset == endOffset)
        {
            _readAnchorStartOffset = 0;
            _readAnchorEndOffset = 0;
            _readAnchorHash = 0;
            return;
        }

        var text = ReadText(textDocument, startOffset, endOffset);
        _readAnchorStartOffset = startOffset;
        _readAnchorEndOffset = endOffset;
        _readAnchorHash = ComputeReadAnchorHash(text, 0, text.Length);
    }

    private bool ReadAnchorMatches()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (_readAnchorStartOffset == 0)
        {
            return true;
        }

        var text = ReadText(_textDocument, _readAnchorStartOffset, _readAnchorEndOffset);
        return ComputeReadAnchorHash(text, 0, text.Length) == _readAnchorHash;
    }

    private static ulong ComputeReadAnchorHash(string text, int startIndex, int length)
    {
        const ulong offsetBasis = 14695981039346656037;
        const ulong prime = 1099511628211;
        var hash = offsetBasis;
        unchecked
        {
            for (var index = startIndex; index < startIndex + length; index++)
            {
                hash = (hash ^ text[index]) * prime;
            }
        }

        return hash;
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