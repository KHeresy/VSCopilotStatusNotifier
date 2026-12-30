using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotShadowDiagnosticsTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private const string Session1 = "11111111-1111-1111-1111-111111111111";

    [TestMethod]
    public void Describe_DoesNotExposeRawSessionToolOrRequestIdentifiers()
    {
        var toolEvent = CopilotEvent.ForToolStart(Now, "secret-tool-call", "secret-tool-name")
            .WithSession("secret-session");
        var permissionEvent = CopilotEvent.ForPermissionSurfaced(Now, "secret-request", "secret-permission")
            .WithSession("secret-session");

        var toolDescription = CopilotShadowDiagnostics.Describe(toolEvent);
        var permissionDescription = CopilotShadowDiagnostics.Describe(permissionEvent);
        var hash = CopilotShadowDiagnostics.HashId("secret-session");

        Assert.IsFalse(toolDescription.Contains("secret-tool-call"));
        Assert.IsFalse(toolDescription.Contains("secret-tool-name"));
        Assert.IsFalse(toolDescription.Contains("secret-session"));
        Assert.IsFalse(permissionDescription.Contains("secret-request"));
        Assert.IsFalse(permissionDescription.Contains("secret-permission"));
        Assert.IsFalse(hash.Contains("secret-session"));
        Assert.AreEqual(8, hash.Length);
    }

    [TestMethod]
    public void ProcessEvents_UsesPrivateCoreAndRaisesTerminalWithoutPublishing()
    {
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        var messages = new List<string>();
        using var diagnostics = new CopilotShadowDiagnostics(
            core,
            clock,
            (area, message) => messages.Add(area + ":" + message));
        diagnostics.ProcessEvents(
                    new[]
                    {
                        CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1),
                        CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now, Session1),
                    },
                    isForeground: true,
                    Now,
                    primarySnapshot: null);

                Assert.AreEqual(2, diagnostics.EventCount);
                Assert.AreEqual(1, diagnostics.TerminalCount);
                Assert.AreEqual(CopilotActivity.Succeeded, core.GetSnapshot(Now).Activity);
        Assert.IsTrue(messages.Any(message => message.StartsWith("ShadowEvent:", StringComparison.Ordinal)));
        Assert.IsTrue(messages.Any(message => message.StartsWith("ShadowTerminal:", StringComparison.Ordinal)));
        Assert.IsFalse(messages.Any(message => message.Contains(Session1)));
    }

    [TestMethod]
    public void Tick_ComparesPrimaryAndShadowSnapshots()
    {
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        var messages = new List<string>();
        using var diagnostics = new CopilotShadowDiagnostics(
            core,
            clock,
            (area, message) => messages.Add(area + ":" + message));
        diagnostics.ProcessEvents(
            new[] { CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1) },
            isForeground: true,
            Now,
            primarySnapshot: null);

        diagnostics.Tick(
            Now,
            isForeground: true,
            new CopilotStatusNotifierSnapshot(
                CopilotActivity.Idle,
                activeSessionCount: 0,
                hasUnacknowledgedTerminal: false,
                terminalSince: null));

        Assert.AreEqual(1, diagnostics.MismatchCount);
        StringAssert.Contains(diagnostics.LastComparison, "primary=Idle");
        StringAssert.Contains(diagnostics.LastComparison, "shadow=Busy");
        Assert.IsTrue(messages.Any(message => message.StartsWith("ShadowDiff:", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void AcknowledgeTerminal_ClearsShadowTerminalState()
    {
        var clock = new FakeCopilotClock(Now);
        using var core = new CopilotStateCoreAdapter(new CopilotStateMachine(clock: clock), clock);
        using var diagnostics = new CopilotShadowDiagnostics(core, clock);
        diagnostics.ProcessEvents(
            new[]
            {
                CopilotEvent.ForSession(CopilotEventKind.SendStarted, Now, Session1),
                CopilotEvent.ForSession(CopilotEventKind.SendCompleted, Now, Session1),
            },
            isForeground: true,
            Now,
            primarySnapshot: null);
        Assert.IsTrue(core.GetSnapshot(Now).HasUnacknowledgedTerminal);

        diagnostics.AcknowledgeTerminal(Now, minimumAge: TimeSpan.Zero);

        Assert.IsFalse(core.GetSnapshot(Now).HasUnacknowledgedTerminal);
    }
}