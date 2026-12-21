using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class TaskbarAttentionPolicyTests
{
    [TestMethod]
    public void FlashDisabled_DoesNotFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        Assert.IsNull(policy.Update(CopilotActivity.Busy, false));
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, false));
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForPermission, false));
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAction, false));
        Assert.IsNull(policy.Update(CopilotActivity.Succeeded, false));
        Assert.IsNull(policy.Update(CopilotActivity.Cancelled, false));
        Assert.IsNull(policy.Update(CopilotActivity.Failed, false));
        Assert.IsNull(policy.Update(CopilotActivity.Idle, false));
    }

    [TestMethod]
    public void WaitingForAnswer_WhenFlashEnabled_StartsContinuousFlashOnlyOnce()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.WaitingForAnswer, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x0000000Fu, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, true));
    }

    [TestMethod]
    public void WaitingForPermission_WhenFlashEnabled_StartsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.WaitingForPermission, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x0000000Fu, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
    }

    [TestMethod]
    public void WaitingForAction_WhenFlashEnabled_StartsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.WaitingForAction, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x0000000Fu, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAction, true));
    }

    [TestMethod]
    public void DisablingFlash_StopsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, true);

        var request = policy.Update(CopilotActivity.WaitingForAnswer, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.AreEqual(0u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.WaitingForAnswer, false));
    }

    [TestMethod]
    public void LeavingWaitingState_StopsContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForPermission, true);

        var request = policy.Update(CopilotActivity.Busy, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Update(CopilotActivity.Busy, false));
    }

    [TestMethod]
    public void SwitchingWaitingStates_DoesNotRestartContinuousFlash()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, true);

        Assert.IsNull(policy.Update(CopilotActivity.WaitingForPermission, true));
    }

    [TestMethod]
    public void Failed_WhenFlashEnabled_FlashesThreeTimesOnlyOnce()
    {
        var policy = new TaskbarAttentionPolicy();

        var request = policy.Update(CopilotActivity.Failed, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0x00000003u, request.Value.Flags);
        Assert.AreEqual(3u, request.Value.Count);
        Assert.IsNull(policy.Update(CopilotActivity.Failed, true));
    }

    [TestMethod]
    public void OtherEnabledStates_FlashThreeTimesOnlyOnce()
    {
        foreach (var activity in new[] { CopilotActivity.Busy, CopilotActivity.Succeeded, CopilotActivity.Cancelled })
        {
            var policy = new TaskbarAttentionPolicy();

            var request = policy.Update(activity, true);

            Assert.IsTrue(request.HasValue, $"{activity} should flash when enabled.");
            Assert.AreEqual(0x00000003u, request.Value.Flags);
            Assert.AreEqual(3u, request.Value.Count);
            Assert.IsNull(policy.Update(activity, true), $"{activity} should not flash again.");
        }
    }

    [TestMethod]
    public void FailedStopsWhenFlashDisabled_AndDoesNotRestart()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.Failed, true);

        var request = policy.Update(CopilotActivity.Failed, false);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Update(CopilotActivity.Failed, true));
    }

    [TestMethod]
    public void NewFailureAfterBusy_CanFlashAgain()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.Failed, true);
        policy.Update(CopilotActivity.Busy, false);

        var request = policy.Update(CopilotActivity.Failed, true);

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(3u, request.Value.Count);
    }

    [TestMethod]
    public void ResetStopsAttentionAndClearsFailureNotification()
    {
        var policy = new TaskbarAttentionPolicy();
        policy.Update(CopilotActivity.WaitingForAnswer, true);

        var request = policy.Reset();

        Assert.IsTrue(request.HasValue);
        Assert.AreEqual(0u, request.Value.Flags);
        Assert.IsNull(policy.Reset());

        policy.Update(CopilotActivity.Failed, true);
        policy.Reset();
        Assert.IsTrue(policy.Update(CopilotActivity.Failed, true).HasValue);
    }
}
