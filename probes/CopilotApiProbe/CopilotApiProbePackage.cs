using System.ComponentModel.Design;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CopilotApiProbe;

[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[Guid(CopilotApiProbePackage.PackageGuidString)]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
public sealed class CopilotApiProbePackage : AsyncPackage
{
    public const string PackageGuidString = "b2c3d4e5-f6a7-4b8c-9d0e-1f2a3b4c5d6e";
    private static readonly Guid CommandSetGuid = new("8f3b2a10-1c4d-4e5f-9a6b-7c8d9e0f1a2b");

    private ProbeRuntime? _runtime;
    private ProbeJournal? _journal;
    private ProbeLog? _log;

    static CopilotApiProbePackage()
    {
        AssemblyResolver.Install();
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CopilotApiProbe");
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "static-ctor.marker"),
                DateTimeOffset.Now.ToString("O"));
        }
        catch
        {
        }
    }

    protected override async Task InitializeAsync(
        CancellationToken cancellationToken,
        IProgress<ServiceProgressData> progress)
    {
        AssemblyResolver.Install();

        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        _log = await ProbeLog.CreateAsync(this, cancellationToken);
        _journal = new ProbeJournal(_log);
        _runtime = new ProbeRuntime(this, _log, _journal);
        await _runtime.StartAsync(cancellationToken);
        await RegisterCommandsAsync();
    }

    private async Task RegisterCommandsAsync()
    {
        if (_runtime is null)
        {
            return;
        }

        var commandService = await GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
        if (commandService is null)
        {
            _log?.WriteLine("IMenuCommandService is unavailable; commands were not registered.");
            return;
        }

        AddCommand(commandService, 0x0100, (sender, args) =>
        {
            var current = _journal?.Scenario ?? "unspecified";
            var scenario = Interaction.InputBox("Scenario name:", "Copilot API Probe", current);
            if (!string.IsNullOrWhiteSpace(scenario))
            {
                _runtime.SetScenario(scenario);
            }
        });

        AddCommand(commandService, 0x0101, (sender, args) =>
        {
            _ = JoinableTaskFactory.RunAsync(() => _runtime.SnapshotAsync(DisposalToken));
        });

        AddCommand(commandService, 0x0102, (sender, args) =>
        {
            _ = JoinableTaskFactory.RunAsync(() => _runtime.ToggleHooksAsync(DisposalToken));
        });

        AddCommand(commandService, 0x0103, (sender, args) =>
        {
            _runtime.TogglePause();
        });

        AddCommand(commandService, 0x0104, (sender, args) =>
        {
            try
            {
                var directory = Path.GetDirectoryName(_runtime.JournalPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Process.Start("explorer.exe", $"/select,\"{_runtime.JournalPath}\"");
                }
            }
            catch (Exception ex)
            {
                _log?.WriteLine($"Open journal folder failed: {ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    private static void AddCommand(
        OleMenuCommandService commandService,
        int commandId,
        EventHandler handler)
    {
        var command = new OleMenuCommand(handler, new CommandID(CommandSetGuid, commandId));
        commandService.AddCommand(command);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                _runtime?.Dispose();
            }
            catch
            {
            }

            try
            {
                _journal?.Dispose();
            }
            catch
            {
            }

            AssemblyResolver.Uninstall();
        }

        base.Dispose(disposing);
    }
}