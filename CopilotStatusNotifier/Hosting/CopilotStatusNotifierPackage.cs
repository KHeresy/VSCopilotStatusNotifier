using System.Runtime.InteropServices;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CopilotStatusNotifier;

[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[Guid("732836f9-9687-4a1e-aa98-b04a19a1c823")]
[ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
public sealed class CopilotStatusNotifierPackage : AsyncPackage
{
    private CopilotStatusNotifierController _controller;

    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var dte = await GetServiceAsync(typeof(DTE)) as DTE2;
        if (dte == null)
        {
            return;
        }

        _controller = new CopilotStatusNotifierController(dte);
        await _controller.StartAsync(this, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (disposing)
        {
            _controller?.Dispose();
            _controller = null;
        }

        base.Dispose(disposing);
    }
}