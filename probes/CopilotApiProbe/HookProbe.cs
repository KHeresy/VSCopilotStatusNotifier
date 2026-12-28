using Microsoft.VisualStudio.Copilot;
using Microsoft.VisualStudio.Copilot.Hooks;

namespace CopilotApiProbe;

internal sealed class HookProbe : ICopilotToolListener, ICopilotSessionListener
{
    private readonly ProbeJournal _journal;

    public HookProbe(ProbeJournal journal)
    {
        _journal = journal;
    }

    public Task<CopilotListenerConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(new CopilotListenerConfiguration
        {
            HookName = "Heresy.CopilotApiProbe",
            HookDisplayName = "Copilot API Probe",
            Hooks = CopilotHookType.All,
        });
    }

    public ValueTask<CopilotPreToolInvocationResult> OnBeforeToolInvocationAsync(
        CopilotPreToolInvocationArgs args,
        CancellationToken cancellationToken)
    {
        _journal.Write("hook.beforeTool", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(args.SessionId.Guid),
            ["tool"] = SafeSummary.ToolInfo(args.ToolInfo),
        });

        return new ValueTask<CopilotPreToolInvocationResult>(new CopilotPreToolInvocationResult
        {
            Continue = true,
            Decision = PreHookTypeDecision.Allow,
        });
    }

    public ValueTask<CopilotPostToolInvocationResult> OnToolInvocationCompletedAsync(
        CopilotPostToolInvocationArgs args,
        CancellationToken cancellationToken)
    {
        _journal.Write("hook.afterTool", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(args.SessionId.Guid),
            ["tool"] = SafeSummary.ToolInfo(args.ToolInfo),
            ["succeeded"] = args.Succeeded,
            ["resultType"] = args.Result?.GetType().Name,
        });

        return new ValueTask<CopilotPostToolInvocationResult>(new CopilotPostToolInvocationResult
        {
            Continue = true,
            Decision = PostHookTypeDecision.Allow,
        });
    }

    public ValueTask<CopilotSessionStartResult> OnBeforeSessionStartAsync(
        CopilotSessionStartArgs args,
        CancellationToken cancellationToken)
    {
        _journal.Write("hook.beforeSessionStart", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(args.SessionId.Guid),
        });

        return new ValueTask<CopilotSessionStartResult>(new CopilotSessionStartResult
        {
            Continue = true,
        });
    }

    public ValueTask<CopilotRequestStartResult> OnBeforeRequestSentAsync(
        CopilotRequestStartArgs args,
        CancellationToken cancellationToken)
    {
        _journal.Write("hook.beforeRequest", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(args.SessionId.Guid),
            ["request"] = SafeSummary.Interaction(args.Request),
        });

        return new ValueTask<CopilotRequestStartResult>(new CopilotRequestStartResult
        {
            Continue = true,
        });
    }

    public ValueTask<CopilotResponseEndResult> OnAfterResponseEndsAsync(
        CopilotResponseEndArgs args,
        CancellationToken cancellationToken)
    {
        _journal.Write("hook.afterResponseEnd", new Dictionary<string, object?>
        {
            ["sessionId"] = SafeSummary.HashGuid(args.SessionId.Guid),
            ["responseEndHookActive"] = args.ResponseEndHookActive,
            ["response"] = args.Response is null ? null : SafeSummary.Interaction(args.Response),
        });

        return new ValueTask<CopilotResponseEndResult>(new CopilotResponseEndResult
        {
            Continue = true,
            Decision = PostHookTypeDecision.Allow,
        });
    }

    public void Dispose()
    {
    }
}