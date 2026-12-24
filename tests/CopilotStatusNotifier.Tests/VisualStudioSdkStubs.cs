using System.Collections;

namespace Microsoft.VisualStudio.Shell
{
    internal static class ThreadHelper
    {
        public static void ThrowIfNotOnUIThread()
        {
        }
    }
}

namespace EnvDTE80
{
    internal interface DTE2
    {
        EnvDTE.ToolWindows ToolWindows { get; }
    }
}

namespace EnvDTE
{
    internal interface ToolWindows
    {
        OutputWindow OutputWindow { get; }
    }

    internal interface OutputWindow
    {
        OutputWindowPanes OutputWindowPanes { get; }
    }

    internal interface OutputWindowPanes : IEnumerable
    {
    }

    internal interface OutputWindowPane
    {
        string Name { get; }
        TextDocument TextDocument { get; }
    }

    internal interface TextDocument
    {
        TextPoint StartPoint { get; }
        TextPoint EndPoint { get; }
    }

    internal interface TextPoint
    {
        int AbsoluteCharOffset { get; }
        EditPoint CreateEditPoint();
    }

    internal interface EditPoint : TextPoint
    {
        void MoveToAbsoluteOffset(int offset);
        string GetText(TextPoint endPoint);
    }
}

namespace CopilotStatusNotifier
{
    internal sealed class CopilotStatusNotifierLog
    {
        public List<(string Area, Exception Exception)> Errors { get; } = new();

        public void Error(string area, Exception exception)
            => Errors.Add((area, exception));
    }
}
