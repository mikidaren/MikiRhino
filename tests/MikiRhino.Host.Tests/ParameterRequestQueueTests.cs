using MikiRhino.Plugin.UI;

namespace MikiRhino.Host.Tests;

public sealed class ParameterRequestQueueTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopRevokesRequestsAlreadyWaitingForConfiguration(bool commit)
    {
        var queue = new ParameterRequestQueue();
        using var gate = new SemaphoreSlim(0, 1);
        var waiting = queue.EnterAsync(gate, queue.Enqueue(commit));
        Assert.False(waiting.IsCompleted);
        queue.CancelPending();
        gate.Release();
        Assert.Null(await waiting);
        Assert.Equal(1, gate.CurrentCount);
        using var fresh = await queue.EnterAsync(gate, queue.Enqueue(commit));
        Assert.NotNull(fresh);
    }

    [Fact]
    public async Task OnlyLatestWaitingPreviewRunsWithoutDroppingExplicitApply()
    {
        var queue = new ParameterRequestQueue();
        using var gate = new SemaphoreSlim(1, 1);
        var old = queue.Enqueue(false);
        var apply = queue.Enqueue(true);
        var latest = queue.Enqueue(false);
        Assert.Null(await queue.EnterAsync(gate, old));
        using (var commit = await queue.EnterAsync(gate, apply)) Assert.NotNull(commit);
        using var preview = await queue.EnterAsync(gate, latest);
        Assert.NotNull(preview);
    }

    [Fact]
    public async Task StopAfterGateAcquisitionInvalidatesBeforeUiExecutionAndReleasesOnce()
    {
        var queue = new ParameterRequestQueue();
        using var gate = new SemaphoreSlim(1, 1);
        var ticket = queue.Enqueue(true);
        var permit = await queue.EnterAsync(gate, ticket);
        Assert.NotNull(permit);
        Assert.Equal(0, gate.CurrentCount);
        queue.CancelPending();
        Assert.Throws<OperationCanceledException>(() => queue.RequireValid(ticket));
        permit.Dispose();
        permit.Dispose();
        Assert.Equal(1, gate.CurrentCount);
    }
}
