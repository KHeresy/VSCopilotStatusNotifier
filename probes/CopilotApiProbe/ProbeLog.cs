using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CopilotApiProbe;

internal sealed class ProbeLog
{
    private static readonly Guid PaneGuid = new("6f2d8a4e-3b1c-4f7a-9c5e-2d8b1a0f4e63");
    private readonly IVsOutputWindowPane? _pane;

    private ProbeLog(IVsOutputWindowPane? pane)
    {
        _pane = pane;
    }

    public static async Task<ProbeLog> CreateAsync(AsyncPackage package, CancellationToken cancellationToken)
    {
        await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        IVsOutputWindowPane? pane = null;
        try
        {
            if (await package.GetServiceAsync(typeof(SVsOutputWindow)) is IVsOutputWindow output)
            {
                var guid = PaneGuid;
                output.CreatePane(ref guid, "Copilot API Probe", fInitVisible: 1, fClearWithSolution: 0);
                output.GetPane(ref guid, out pane);
                pane?.Activate();
            }
        }
        catch
        {
        }

        return new ProbeLog(pane);
    }

    public void WriteLine(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}";
        try
        {
            _pane?.OutputStringThreadSafe(line);
        }
        catch
        {
        }

        try
        {
            ActivityLog.LogInformation("CopilotApiProbe", message);
        }
        catch
        {
        }
    }
}