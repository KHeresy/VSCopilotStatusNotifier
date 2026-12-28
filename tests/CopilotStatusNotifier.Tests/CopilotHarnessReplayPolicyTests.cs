using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotHarnessReplayPolicyTests
{
    [TestMethod]
    public void ShouldObserveTool_SkipsReplayedToolCalls()
    {
        Assert.IsTrue(HarnessObservationPolicy.ShouldObserveTool(isReplayed: false));
        Assert.IsFalse(HarnessObservationPolicy.ShouldObserveTool(isReplayed: true));
    }

    [TestMethod]
    public void ShouldSurfaceInitialState_OnlyAcceptsPending()
    {
        Assert.IsTrue(HarnessObservationPolicy.ShouldSurfaceInitialState("Pending"));
        Assert.IsFalse(HarnessObservationPolicy.ShouldSurfaceInitialState("Accepted"));
        Assert.IsFalse(HarnessObservationPolicy.ShouldSurfaceInitialState("Rejected"));
        Assert.IsFalse(HarnessObservationPolicy.ShouldSurfaceInitialState("Completed"));
        Assert.IsFalse(HarnessObservationPolicy.ShouldSurfaceInitialState(null));
    }

    [TestMethod]
    public async Task HistoryGate_RetriesUntilHistoryIsReady()
    {
        var attempts = 0;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new HarnessHistoryReadinessGate(
            _ =>
            {
                attempts++;
                return attempts < 3
                    ? Task.FromException(new InvalidOperationException())
                    : Task.CompletedTask;
            },
            () => ready.TrySetResult(true),
            retryDelay: TimeSpan.FromMilliseconds(1));

        gate.Start();

        Assert.IsTrue(await WaitAsync(ready.Task));
        Assert.AreEqual(3, attempts);
    }

    [TestMethod]
    public async Task HistoryGate_NonRetryableFailure_CallsOnFailed()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCalled = false;
        using var gate = new HarnessHistoryReadinessGate(
            _ => Task.FromException(new TimeoutException()),
            () => readyCalled = true,
            ex => failed.TrySetResult(ex),
            retryDelay: TimeSpan.FromMilliseconds(1));

        gate.Start();

        Assert.IsInstanceOfType(await WaitAsync(failed.Task), typeof(TimeoutException));
        Assert.IsFalse(readyCalled);
    }

    [TestMethod]
    public async Task HistoryGate_PermanentInvalidOperation_CallsOnFailed()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var gate = new HarnessHistoryReadinessGate(
            _ =>
            {
                attempts++;
                return Task.FromException(new InvalidOperationException("unavailable", new IOException()));
            },
            () => { },
            ex => failed.TrySetResult(ex),
            shouldRetry: ex => ex is InvalidOperationException && ex.InnerException is null,
            retryDelay: TimeSpan.FromMilliseconds(1));

        gate.Start();

        Assert.IsInstanceOfType(await WaitAsync(failed.Task), typeof(InvalidOperationException));
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task HistoryGate_DisposeCancelsPendingWait()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new HarnessHistoryReadinessGate(
            async cancellationToken =>
            {
                entered.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    cancelled.TrySetResult(true);
                    throw;
                }
            },
            () => { },
            retryDelay: TimeSpan.FromMilliseconds(1));

        gate.Start();
        Assert.IsTrue(await WaitAsync(entered.Task));

        gate.Dispose();

        Assert.IsTrue(await WaitAsync(cancelled.Task));
    }

    [TestMethod]
    public async Task HistoryGate_StartIsIdempotent()
    {
        var attempts = 0;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new HarnessHistoryReadinessGate(
            _ =>
            {
                attempts++;
                return Task.CompletedTask;
            },
            () => ready.TrySetResult(true));

        gate.Start();
        gate.Start();
        Assert.IsTrue(await WaitAsync(ready.Task));
        await Task.Delay(20);

        Assert.AreEqual(1, attempts);
    }

    private static async Task<T> WaitAsync<T>(Task<T> task)
    {
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.AreSame(task, completed, "The operation did not complete before the timeout.");
        return await task;
    }
}