using MikiRhino.Agent.Safety;

namespace MikiRhino.Agent.Tests;

public sealed class ParameterApplyOperationTests
{
    [Theory]
    [InlineData(ExecutionMode.InteractiveApproval)]
    [InlineData(ExecutionMode.YoloAutoApprove)]
    public async Task CommitHonorsExecutionMode(ExecutionMode mode)
    {
        var approvals = 0; var executions = 0;
        var gate = new SafetyGate(mode, (request, _) =>
        {
            approvals++; Assert.Equal(ApprovalKind.DestructiveChange, request.Kind); Assert.False(request.NonBypassable);
            return Task.FromResult(false);
        });
        var result = await ParameterApplyOperation.RunAsync(true, gate, "Apply", "width: 5", _ => Task.CompletedTask,
            _ => { executions++; return Task.FromResult(1); });
        var automatic = mode == ExecutionMode.YoloAutoApprove;
        Assert.Equal(automatic, result.Approved);
        Assert.Equal(automatic ? 0 : 1, approvals);
        Assert.Equal(automatic ? 1 : 0, executions);
    }

    [Fact]
    public async Task DocumentChangeWhileApprovalIsPendingPreventsTheWrite()
    {
        var stale = false; var executions = 0; var validations = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => { stale = true; return Task.FromResult(true); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => ParameterApplyOperation.RunAsync(true, gate, "Apply", "width: 5",
            _ => { validations++; if (stale) throw new InvalidOperationException("stale"); return Task.CompletedTask; },
            _ => { executions++; return Task.FromResult(1); }));
        Assert.Equal(2, validations); Assert.Equal(0, executions);
    }

    [Fact]
    public async Task PreviewStillValidatesItsHostCapabilityWithoutCommitApproval()
    {
        var validations = 0; var executions = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => throw new InvalidOperationException("unexpected approval"));
        var result = await ParameterApplyOperation.RunAsync(false, gate, "Preview", "width: 5",
            _ => { validations++; return Task.CompletedTask; }, _ => { executions++; return Task.FromResult(7); });
        Assert.True(result.Approved); Assert.Equal(7, result.Result); Assert.Equal(2, validations); Assert.Equal(1, executions);
    }

    [Fact]
    public async Task CancellationBeforeExecutionCannotWriteButCompletedReceiptIsKept()
    {
        using var cancellation = new CancellationTokenSource(); var executions = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => { cancellation.Cancel(); return Task.FromResult(true); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ParameterApplyOperation.RunAsync(true, gate, "Apply", "width: 5",
            _ => Task.CompletedTask, _ => { executions++; return Task.FromResult(1); }, cancellation.Token));
        Assert.Equal(0, executions);
        using var after = new CancellationTokenSource();
        var receipt = await ParameterApplyOperation.RunAsync(false, gate, "Preview", "width: 5", _ => Task.CompletedTask,
            _ => { after.Cancel(); return Task.FromResult(8); }, after.Token);
        Assert.True(receipt.Approved); Assert.Equal(8, receipt.Result);
    }
}
