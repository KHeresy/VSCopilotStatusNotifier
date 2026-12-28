using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotToastNotificationProtocolTests
{
    [TestMethod]
    public void CreateGroupId_IncludesProcessIdAndUniqueInstanceId()
    {
        var first = CopilotToastNotificationProtocol.CreateGroupId(1234);
        var second = CopilotToastNotificationProtocol.CreateGroupId(1234);

        Assert.AreNotEqual(first, second);
        Assert.IsTrue(first.StartsWith("vs-1234-", StringComparison.Ordinal));
        Assert.IsTrue(CopilotToastNotificationProtocol.TryParseGroupId(first, out var firstProcessId));
        Assert.AreEqual(1234, firstProcessId);
        Assert.IsTrue(CopilotToastNotificationProtocol.TryParseGroupId(second, out var secondProcessId));
        Assert.AreEqual(1234, secondProcessId);
    }

    [TestMethod]
    public void CreateGroupId_RejectsNonPositiveProcessId()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CopilotToastNotificationProtocol.CreateGroupId(0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CopilotToastNotificationProtocol.CreateGroupId(-1));
    }

    [TestMethod]
    public void TryParseGroupId_RejectsMalformedGroups()
    {
        var instanceId = Guid.NewGuid().ToString("N");
        var invalidGroups = new[]
        {
            null,
            string.Empty,
            "vs-",
            "vs-42",
            "vs-42-",
            "vs-0-" + instanceId,
            "vs--" + instanceId,
            "vs-42-" + instanceId + "0",
            "vs-42-" + Guid.NewGuid().ToString("D"),
            "other-42-" + instanceId,
            "vs-42-" + new string('g', 32),
        };

        foreach (var group in invalidGroups)
        {
            Assert.IsFalse(
                CopilotToastNotificationProtocol.TryParseGroupId(group, out var processId),
                $"Group '{group}' should be rejected.");
            Assert.AreEqual(0, processId);
        }
    }

    [TestMethod]
    public void TryParseGroupId_AcceptsGeneratedGroup()
    {
        var group = CopilotToastNotificationProtocol.CreateGroupId(98765, Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));

        Assert.AreEqual("vs-98765-0123456789abcdef0123456789abcdef", group);
        Assert.IsTrue(CopilotToastNotificationProtocol.TryParseGroupId(group, out var processId));
        Assert.AreEqual(98765, processId);
    }

    [TestMethod]
    public void BuildArguments_UseExpectedCommandLineFormat()
    {
        var group = CopilotToastNotificationProtocol.CreateGroupId(1234, Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));

        Assert.AreEqual(
            "--notify Busy \"C:\\Program Files\\Microsoft Visual Studio\\2022\\Enterprise\\Common7\\IDE\\devenv.exe\" 1234 4660 \"vs-1234-0123456789abcdef0123456789abcdef\" 638000000000000000",
            CopilotToastNotificationProtocol.BuildNotifyArguments(
                "Busy",
                @"C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Common7\IDE\devenv.exe",
                1234,
                new IntPtr(0x1234),
                group,
                638000000000000000L));
        Assert.AreEqual("--clear \"vs-1234-0123456789abcdef0123456789abcdef\"", CopilotToastNotificationProtocol.BuildClearArguments(group));
        Assert.AreEqual("--dismiss \"vs-1234-0123456789abcdef0123456789abcdef\"", CopilotToastNotificationProtocol.BuildDismissArguments(group));
        Assert.AreEqual("--repair", CopilotToastNotificationProtocol.BuildRepairArguments());
        Assert.AreEqual("--unregister", CopilotToastNotificationProtocol.BuildUnregisterArguments());
    }

    [TestMethod]
    public void TryGetPayloadArgument_ParsesSingleAndDoubleQuotedLaunchAttributes()
    {
        var singleQuotedPayload =
            "<toast launch='notificationGroup=vs-1234-0123456789abcdef0123456789abcdef;visualStudioPath=C:\\VS\\devenv.exe;visualStudioProcessId=1234;visualStudioProcessStartTime=638000000000000000;visualStudioWindowHandle=4660'>" +
            "<visual><binding template='ToastGeneric'><text>Copilot Status Notifier</text></binding></visual></toast>";
        var doubleQuotedPayload =
            "<toast launch=\"notificationGroup=vs-1234-0123456789abcdef0123456789abcdef;visualStudioPath=C:\\VS\\devenv.exe;visualStudioProcessId=1234;visualStudioProcessStartTime=638000000000000000;visualStudioWindowHandle=4660\">" +
            "<visual><binding template=\"ToastGeneric\"><text>Copilot Status Notifier</text></binding></visual></toast>";

        foreach (var payload in new[] { singleQuotedPayload, doubleQuotedPayload })
        {
            Assert.IsTrue(CopilotToastNotificationProtocol.TryGetPayloadArgument(
                payload,
                CopilotToastNotificationProtocol.NotificationGroupArgument,
                out var group));
            Assert.AreEqual("vs-1234-0123456789abcdef0123456789abcdef", group);

            Assert.IsTrue(CopilotToastNotificationProtocol.TryGetPayloadArgument(
                payload,
                CopilotToastNotificationProtocol.VisualStudioPathArgument,
                out var visualStudioPath));
            Assert.AreEqual(@"C:\VS\devenv.exe", visualStudioPath);

            Assert.IsTrue(CopilotToastNotificationProtocol.TryGetLegacyProcessId(payload, out var processId));
            Assert.AreEqual(1234, processId);

            Assert.IsTrue(CopilotToastNotificationProtocol.TryGetProcessStartTime(payload, out var startTimeTicks));
            Assert.AreEqual(638000000000000000L, startTimeTicks);
        }
    }

    [TestMethod]
    public void TryGetPayloadArgument_DecodesXmlEscapedValues()
    {
        var payload =
            "<toast launch='visualStudioPath=C:\\Users\\O&apos;Brien\\A&amp;B&lt;C&gt;\\devenv.exe;visualStudioProcessId=1234'>" +
            "<visual><binding template='ToastGeneric'><text>Copilot Status Notifier</text></binding></visual></toast>";

        Assert.IsTrue(CopilotToastNotificationProtocol.TryGetPayloadArgument(
            payload,
            CopilotToastNotificationProtocol.VisualStudioPathArgument,
            out var visualStudioPath));
        Assert.AreEqual(@"C:\Users\O'Brien\A&B<C>\devenv.exe", visualStudioPath);
        Assert.IsTrue(CopilotToastNotificationProtocol.TryGetLegacyProcessId(payload, out var processId));
        Assert.AreEqual(1234, processId);
    }

    [TestMethod]
    public void TryGetPayloadArgument_ReturnsFalseWhenArgumentIsMissingOrPayloadIsEmpty()
    {
        Assert.IsFalse(CopilotToastNotificationProtocol.TryGetPayloadArgument(null, "visualStudioProcessId", out var value));
        Assert.AreEqual(string.Empty, value);
        Assert.IsFalse(CopilotToastNotificationProtocol.TryGetPayloadArgument(string.Empty, "visualStudioProcessId", out value));
        Assert.IsFalse(CopilotToastNotificationProtocol.TryGetPayloadArgument(
            "<toast launch='visualStudioPath=C:\\VS\\devenv.exe'/>",
            "visualStudioProcessId",
            out value));
        Assert.IsFalse(CopilotToastNotificationProtocol.TryGetPayloadArgument(
            "<toast launch='visualStudioPath=C:\\VS\\devenv.exe'/>",
            string.Empty,
            out value));
    }

    [TestMethod]
    public void TryGetLegacyProcessId_RejectsInvalidProcessIds()
    {
        foreach (var processIdText in new[] { "0", "-1", "abc", "12x" })
        {
            var payload = $"<toast launch='visualStudioProcessId={processIdText}'/>";
            Assert.IsFalse(
                CopilotToastNotificationProtocol.TryGetLegacyProcessId(payload, out var processId),
                $"Process id '{processIdText}' should be rejected.");
            Assert.AreEqual(0, processId);
        }
    }

    [TestMethod]
    public void TryGetProcessStartTime_RejectsInvalidStartTimes()
    {
        foreach (var startTimeText in new[] { "0", "-1", "abc", "12x" })
        {
            var payload = $"<toast launch='visualStudioProcessStartTime={startTimeText}'/>";
            Assert.IsFalse(
                CopilotToastNotificationProtocol.TryGetProcessStartTime(payload, out var startTimeTicks),
                $"Start time '{startTimeText}' should be rejected.");
            Assert.AreEqual(0L, startTimeTicks);
        }
    }

    [TestMethod]
    public void ActivationPolicy_ReturnsInstanceGoneWhenOriginalInstanceIsMissingOrReplaced()
    {
        Assert.AreEqual(
            CopilotToastActivationDecision.InstanceGone,
            CopilotToastActivationPolicy.Decide(
                processExists: false,
                processPathMatches: true,
                processStartTimeMatches: true,
                hasStoredWindowHandle: true,
                storedWindowOwned: true,
                mainWindowOwned: true));
        Assert.AreEqual(
            CopilotToastActivationDecision.InstanceGone,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: false,
                processStartTimeMatches: true,
                hasStoredWindowHandle: true,
                storedWindowOwned: true,
                mainWindowOwned: true));
        Assert.AreEqual(
            CopilotToastActivationDecision.InstanceGone,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: true,
                processStartTimeMatches: false,
                hasStoredWindowHandle: true,
                storedWindowOwned: true,
                mainWindowOwned: true));
    }

    [TestMethod]
    public void ActivationPolicy_ActivatesOnlyOwnedWindows()
    {
        Assert.AreEqual(
            CopilotToastActivationDecision.ActivateWindow,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: true,
                processStartTimeMatches: true,
                hasStoredWindowHandle: true,
                storedWindowOwned: true,
                mainWindowOwned: false));
        Assert.AreEqual(
            CopilotToastActivationDecision.ActivationFailed,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: true,
                processStartTimeMatches: true,
                hasStoredWindowHandle: true,
                storedWindowOwned: false,
                mainWindowOwned: true));
        Assert.AreEqual(
            CopilotToastActivationDecision.ActivateWindow,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: true,
                processStartTimeMatches: true,
                hasStoredWindowHandle: false,
                storedWindowOwned: false,
                mainWindowOwned: true));
        Assert.AreEqual(
            CopilotToastActivationDecision.ActivationFailed,
            CopilotToastActivationPolicy.Decide(
                processExists: true,
                processPathMatches: true,
                processStartTimeMatches: true,
                hasStoredWindowHandle: false,
                storedWindowOwned: false,
                mainWindowOwned: false));
    }
}