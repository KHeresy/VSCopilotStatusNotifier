using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class TaskbarAttentionPolicyTests
{
    [TestMethod]
    public void BusyAndInactiveStates_DoNotFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        Assert.IsNull(policy.Update(CopilotActivity.Busy, false));
        Assert.IsNull(policy.Update(CopilotActivity.Succeeded, false));
        Assert.IsNull(policy.Update(CopilotActivity.Cancelled, false));
        Assert.IsNull(policy.Update(CopilotActivity.Idle, false));
    }

    [TestMethod]
    public void WaitingForAnswer_InBackground_StartsContinuousFlashOnlyOnce()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.WaitingForAnswer, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x0000000Eu, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, false));
    }

    [TestMethod]
    public void WaitingForPermission_InBackground_StartsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.WaitingForPermission, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x0000000Eu, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
    }

    [TestMethod]
    public void WaitingInForeground_DoesNotStartFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, true));
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForPermission, true));
    }

    [TestMethod]
    public void ReturningToForeground_StopsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, false);

        var request = policy.Update(CopilotActivity.WaitingForAnswer, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, true));
    }

    [TestMethod]
    public void LeavingWaitingState_StopsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForPermission, false);

        var request = policy.Update(CopilotActivity.Busy, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Update(CopilotActivity.Busy, false));
    }

    [TestMethod]
    public void SwitchingWaitingStates_DoesNotRestartContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, false);

        Assert.IsNull(policy.Update(CopilotActivity.WaitingForPermission, false));
    }

    [TestMethod]
    public void FailedInBackground_FlashesThreeTimesOnlyOnce()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.Failed, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x00000002u, request.Value.Flags);
        Assert.AreEqual(3u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.Failed, false));
    }

    [TestMethod]
    public void FailedInForeground_DoesNotFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        Assert.IsNull(policy.Update(CopilotActivity.Failed, true));
    }

    [TestMethod]
    public void FailedStopsWhenReturningToForeground_AndDoesNotRestart()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.Failed, false);

        var request = policy.Update(CopilotActivity.Failed, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Update(CopilotActivity.Failed, false));
    }

    [TestMethod]
    public void NewFailureAfterBusy_CanFlashAgain()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.Failed, false);
        policy.Update(CopilotActivity.Busy, false);

        var request = policy.Update(CopilotActivity.Failed, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(3u, request.Value.Count);
    }

    [TestMethod]
    public void ResetStopsAttentionAndClearsFailureNotification()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, false);

        var request = policy.Reset();

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Reset());

        policy.Update(CopilotActivity.Failed, false);
        policy.Reset();
        Assert.IsTrue(policy.Update(CopilotActivity.Failed, false).HasValue);
    }
}
