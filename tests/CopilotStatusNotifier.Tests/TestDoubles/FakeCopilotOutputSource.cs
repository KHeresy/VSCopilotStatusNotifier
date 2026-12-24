using System.Collections;
using System.Runtime.InteropServices;
using System.Text;
using EnvDTE;
using EnvDTE80;

namespace CopilotStatusNotifier.Tests;

internal sealed class FakeCopilotOutputSource
{
    private readonly FakeTextDocument _document = new();
    private readonly FakeOutputWindowPane _pane;
    private readonly FakeOutputWindowPanes _panes;

    public FakeCopilotOutputSource()
    {
        _pane = new FakeOutputWindowPane(CopilotOutputMonitor.CopilotPaneName, _document);
        _panes = new FakeOutputWindowPanes(_pane);
        var outputWindow = new FakeOutputWindow(_panes);
        Dte = new FakeDte(new FakeToolWindows(outputWindow));
    }

    public DTE2 Dte { get; }

    public void AppendLine(string line)
        => _document.Append(line + "\r\n");

    public void ReplaceText(string text)
        => _document.ReplaceText(text);

    public void RemovePane()
    {
        _document.IsAvailable = false;
        _panes.Remove(_pane);
    }

    public void RestorePane()
    {
        _document.IsAvailable = true;
        _panes.Add(_pane);
    }
}

internal sealed class FakeDte : DTE2
{
    public FakeDte(ToolWindows toolWindows)
    {
        ToolWindows = toolWindows;
    }

    public ToolWindows ToolWindows { get; }
}

internal sealed class FakeToolWindows : ToolWindows
{
    public FakeToolWindows(OutputWindow outputWindow)
    {
        OutputWindow = outputWindow;
    }

    public OutputWindow OutputWindow { get; }
}

internal sealed class FakeOutputWindow : OutputWindow
{
    public FakeOutputWindow(OutputWindowPanes outputWindowPanes)
    {
        OutputWindowPanes = outputWindowPanes;
    }

    public OutputWindowPanes OutputWindowPanes { get; }
}

internal sealed class FakeOutputWindowPanes : OutputWindowPanes
{
    private readonly List<OutputWindowPane> _panes;

    public FakeOutputWindowPanes(params OutputWindowPane[] panes)
    {
        _panes = panes.ToList();
    }

    public void Add(OutputWindowPane pane)
        => _panes.Add(pane);

    public void Remove(OutputWindowPane pane)
        => _panes.Remove(pane);

    public IEnumerator GetEnumerator()
        => _panes.GetEnumerator();
}

internal sealed class FakeOutputWindowPane : OutputWindowPane
{
    public FakeOutputWindowPane(string name, TextDocument textDocument)
    {
        Name = name;
        TextDocument = textDocument;
    }

    public string Name { get; }
    public TextDocument TextDocument { get; }
}

internal sealed class FakeTextDocument : TextDocument
{
    private readonly StringBuilder _text = new();
    private readonly List<LineStart> _lineStarts = new() { new LineStart(1, 0) };
    private int _endOffset = 1;

    public bool IsAvailable { get; set; } = true;
    public TextPoint StartPoint => new FakeTextPoint(this, 1);
    public TextPoint EndPoint => IsAvailable
        ? new FakeTextPoint(this, _endOffset)
        : throw new COMException("The Output pane is unavailable.");

    public void Append(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var startIndex = _text.Length;
        _text.Append(text);
        UpdateLineStarts(startIndex, _text.Length);
    }

    public void ReplaceText(string text)
    {
        _text.Clear();
        _lineStarts.Clear();
        _lineStarts.Add(new LineStart(1, 0));
        _endOffset = 1;
        if (!string.IsNullOrEmpty(text))
        {
            _text.Append(text);
            UpdateLineStarts(0, _text.Length);
        }
    }

    public string GetText(int startOffset, int endOffset)
    {
        ValidateOffset(startOffset);
        ValidateOffset(endOffset);
        if (endOffset < startOffset)
        {
            throw new ArgumentException("The end offset must not precede the start offset.");
        }

        var startIndex = GetStringIndex(startOffset);
        var endIndex = GetStringIndex(endOffset);
        return _text.ToString(startIndex, endIndex - startIndex);
    }

    public void ValidateOffset(int offset)
    {
        if (offset < 1 || offset > _endOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
    }

    private void UpdateLineStarts(int startIndex, int endIndex)
    {
        var offset = _endOffset;
        var index = startIndex;

        // A CRLF split across two appends is still one DTE position.
        if (index < endIndex && _text[index] == '\n' && index > 0 && _text[index - 1] == '\r')
        {
            var last = _lineStarts[_lineStarts.Count - 1];
            _lineStarts[_lineStarts.Count - 1] = new LineStart(last.Offset, index + 1);
            index++;
        }

        while (index < endIndex)
        {
            var current = _text[index];
            if (current == '\r' && index + 1 < endIndex && _text[index + 1] == '\n')
            {
                index += 2;
                offset++;
                _lineStarts.Add(new LineStart(offset, index));
            }
            else if (current == '\r' || current == '\n')
            {
                index++;
                offset++;
                _lineStarts.Add(new LineStart(offset, index));
            }
            else
            {
                index++;
                offset++;
            }
        }

        _endOffset = offset;
    }

    private int GetStringIndex(int offset)
    {
        if (offset == _endOffset)
        {
            return _text.Length;
        }

        var low = 0;
        var high = _lineStarts.Count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (_lineStarts[mid].Offset <= offset)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        var lineStart = _lineStarts[low];
        var currentOffset = lineStart.Offset;
        var index = lineStart.StringIndex;
        while (currentOffset < offset)
        {
            if (_text[index] == '\r' && index + 1 < _text.Length && _text[index + 1] == '\n')
            {
                index += 2;
            }
            else
            {
                index++;
            }

            currentOffset++;
        }

        return index;
    }

    private readonly struct LineStart
    {
        public LineStart(int offset, int stringIndex)
        {
            Offset = offset;
            StringIndex = stringIndex;
        }

        public int Offset { get; }
        public int StringIndex { get; }
    }
}

internal abstract class FakeTextPointBase : TextPoint
{
    protected FakeTextPointBase(FakeTextDocument document, int offset)
    {
        Document = document;
        AbsoluteCharOffset = offset;
    }

    protected FakeTextDocument Document { get; }
    public int AbsoluteCharOffset { get; protected set; }

    public EditPoint CreateEditPoint()
        => new FakeEditPoint(Document, AbsoluteCharOffset);
}

internal sealed class FakeTextPoint : FakeTextPointBase
{
    public FakeTextPoint(FakeTextDocument document, int offset)
        : base(document, offset)
    {
    }
}

internal sealed class FakeEditPoint : FakeTextPointBase, EditPoint
{
    public FakeEditPoint(FakeTextDocument document, int offset)
        : base(document, offset)
    {
    }

    public void MoveToAbsoluteOffset(int offset)
    {
        Document.ValidateOffset(offset);
        AbsoluteCharOffset = offset;
    }

    public string GetText(TextPoint endPoint)
    {
        var fakeEndPoint = (FakeTextPointBase)endPoint;
        return Document.GetText(AbsoluteCharOffset, fakeEndPoint.AbsoluteCharOffset);
    }
}
