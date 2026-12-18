using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatus.Tests;

[TestClass]
public sealed class CopilotNotificationPolicyTests
{
    [TestMethod]
    public void WaitingAndFailedActivities_AreNotifiable()
    {
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAnswer));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForPermission));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Failed));
    }

    [TestMethod]
    public void BusyTerminalAndIdleActivities_AreNotNotifiable()
    {
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Idle));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Busy));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Succeeded));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Cancelled));
    }
}
