using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotNotificationPolicyTests
{
    [TestMethod]
    public void DefaultSettings_KeepExistingNotificationsEnabled()
    {
        var settings = CopilotNotificationSettings.Default;

        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Idle, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Busy, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAnswer, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForPermission, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Succeeded, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Cancelled, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Failed, settings));
    }

    [TestMethod]
    public void TryCreate_MapsUnifiedSettingsRowsToNotificationPolicy()
    {
        var rows = new[]
        {
            new KeyValuePair<string, bool>("Idle", true),
            new KeyValuePair<string, bool>("Working", false),
            new KeyValuePair<string, bool>("Waiting for an answer", false),
            new KeyValuePair<string, bool>("Waiting for permission", true),
            new KeyValuePair<string, bool>("Succeeded", true),
            new KeyValuePair<string, bool>("Cancelled", false),
            new KeyValuePair<string, bool>("Failed", false),
        };

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(rows, out var settings, out var error), error);
        Assert.IsTrue(settings.NotifyWhenIdle);
        Assert.IsFalse(settings.NotifyWhenBusy);
        Assert.IsFalse(settings.NotifyWhenWaitingForAnswer);
        Assert.IsTrue(settings.NotifyWhenWaitingForPermission);
        Assert.IsTrue(settings.NotifyWhenSucceeded);
        Assert.IsFalse(settings.NotifyWhenCancelled);
        Assert.IsFalse(settings.NotifyWhenFailed);
    }

    [TestMethod]
    public void TryCreate_RejectsMissingUnknownAndDuplicateRows()
    {
        var validRows = new[]
        {
            new KeyValuePair<string, bool>("Idle", false),
            new KeyValuePair<string, bool>("Working", false),
            new KeyValuePair<string, bool>("Waiting for an answer", true),
            new KeyValuePair<string, bool>("Waiting for permission", true),
            new KeyValuePair<string, bool>("Succeeded", false),
            new KeyValuePair<string, bool>("Cancelled", false),
            new KeyValuePair<string, bool>("Failed", true),
        };

        Assert.IsFalse(CopilotNotificationSettings.TryCreate(validRows.Take(6), out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows.Append(new KeyValuePair<string, bool>("Other", false)), out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows.Append(new KeyValuePair<string, bool>("Idle", true)), out _, out _));
    }

    [TestMethod]
    public void SettingsCanEnableEachActivityIndependently()
    {
        var activities = (CopilotActivity[])Enum.GetValues(typeof(CopilotActivity));
        foreach (var enabledActivity in activities)
        {
            var settings = new CopilotNotificationSettings(
                notifyWhenIdle: enabledActivity == CopilotActivity.Idle,
                notifyWhenBusy: enabledActivity == CopilotActivity.Busy,
                notifyWhenWaitingForAnswer: enabledActivity == CopilotActivity.WaitingForAnswer,
                notifyWhenWaitingForPermission: enabledActivity == CopilotActivity.WaitingForPermission,
                notifyWhenSucceeded: enabledActivity == CopilotActivity.Succeeded,
                notifyWhenCancelled: enabledActivity == CopilotActivity.Cancelled,
                notifyWhenFailed: enabledActivity == CopilotActivity.Failed);

            foreach (var activity in activities)
            {
                Assert.AreEqual(
                    activity == enabledActivity,
                    CopilotNotificationPolicy.ShouldNotify(activity, settings),
                    $"Only {enabledActivity} should be enabled.");
            }
        }
    }
}
