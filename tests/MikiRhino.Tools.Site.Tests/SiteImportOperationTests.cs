using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class SiteImportOperationTests
{
    private static readonly SiteContextModel Model = new(new(22.3, 114.2, 500), [], [], [], []);

    [Fact]
    public async Task DenialNeverReadsInputOrOpensACommit()
    {
        var reads = 0; var commits = 0;
        var result = await SiteImportOperation.RunAsync(
            _ => Task.FromResult(false), _ => { reads++; return Task.FromResult(Model); },
            (_, _) => { commits++; return Task.FromResult("committed"); });
        Assert.False(result.Approved);
        Assert.Null(result.Result);
        Assert.Equal(0, reads);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task ApprovalCompletesBeforeAnyInputAndReadCompletesBeforeCommit()
    {
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var input = new TaskCompletionSource<SiteContextModel>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var operation = SiteImportOperation.RunAsync(async _ => { order.Add("approve"); return await approval.Task; },
            async _ => { order.Add("read"); readStarted.SetResult(); return await input.Task; },
            (model, _) => { Assert.Same(Model, model); order.Add("commit"); return Task.FromResult(42); });
        Assert.Equal(["approve"], order);
        approval.SetResult(true);
        await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["approve", "read"], order);
        input.SetResult(Model);
        Assert.Equal((true, 42), await operation);
        Assert.Equal(["approve", "read", "commit"], order);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationDuringApprovalOrReadCannotCommit(bool duringApproval)
    {
        using var cancellation = new CancellationTokenSource();
        var reads = 0; var commits = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SiteImportOperation.RunAsync(
            _ => { if (duringApproval) cancellation.Cancel(); return Task.FromResult(true); },
            _ => { reads++; cancellation.Cancel(); return Task.FromResult(Model); },
            (_, _) => { commits++; return Task.FromResult(1); }, cancellation.Token));
        Assert.Equal(duringApproval ? 0 : 1, reads);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task FailedReadOrStaleDocumentIsReportedWithoutClaimingACommit()
    {
        var commits = 0;
        await Assert.ThrowsAsync<IOException>(() => SiteImportOperation.RunAsync<int>(
            _ => Task.FromResult(true), _ => throw new IOException("invalid local file"),
            (_, _) => { commits++; return Task.FromResult(1); }));
        Assert.Equal(0, commits);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SiteImportOperation.RunAsync<int>(
            _ => Task.FromResult(true), _ => Task.FromResult(Model),
            (_, _) => throw new InvalidOperationException("stale document")));
    }

    [Fact]
    public async Task CancellationAfterSuccessfulAtomicCommitRetainsItsResult()
    {
        using var cancellation = new CancellationTokenSource();
        var result = await SiteImportOperation.RunAsync(_ => Task.FromResult(true), _ => Task.FromResult(Model),
            (_, _) => { cancellation.Cancel(); return Task.FromResult(7); }, cancellation.Token);
        Assert.True(result.Approved);
        Assert.Equal(7, result.Result);
    }
}
