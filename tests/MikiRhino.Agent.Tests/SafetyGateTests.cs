using MikiRhino.Agent.Safety;

namespace MikiRhino.Agent.Tests;

public sealed class SafetyGateTests
{
    [Theory]
    [InlineData(ApprovalKind.ToolWrite)]
    [InlineData(ApprovalKind.DesignBasis)]
    [InlineData(ApprovalKind.DestructiveChange)]
    public async Task YoloAutoApprovesUndoProtectedWritesAndBasis(ApprovalKind kind)
    {
        var calls = 0;
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => { calls++; return Task.FromResult(false); });
        var request = Request(kind);
        Assert.False(request.NonBypassable);
        Assert.True(await gate.RequestApprovalAsync(request));
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(ApprovalKind.EndpointSwitch, false)]
    [InlineData(ApprovalKind.DestructiveChange, true)]
    public async Task YoloAlwaysPromptsForNonBypassableGatesAndHonorsDeclines(ApprovalKind kind, bool explicitConsent)
    {
        var request = Request(kind) with { RequiresExplicitApproval = explicitConsent };
        var seen = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (approval, _) => { seen.Add(approval); return Task.FromResult(false); });
        Assert.True(request.NonBypassable);
        Assert.False(await gate.RequestApprovalAsync(request));
        Assert.Same(request, Assert.Single(seen));
    }

    [Theory]
    [InlineData(ApprovalKind.ToolWrite)]
    [InlineData(ApprovalKind.DesignBasis)]
    [InlineData(ApprovalKind.DestructiveChange)]
    [InlineData(ApprovalKind.EndpointSwitch)]
    public async Task InteractiveModeAlwaysUsesTheUserHandler(ApprovalKind kind)
    {
        var calls = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => { calls++; return Task.FromResult(true); });
        Assert.True(await gate.RequestApprovalAsync(Request(kind)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ModeChangesUpdateBasisAndEndpointPolicyImmediately()
    {
        var calls = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => { calls++; return Task.FromResult(false); });
        Assert.False(await gate.RequestApprovalAsync(Request(ApprovalKind.ToolWrite)));
        gate.Mode = ExecutionMode.YoloAutoApprove;
        Assert.True(await gate.RequestApprovalAsync(Request(ApprovalKind.ToolWrite)));
        Assert.True(await gate.RequestApprovalAsync(Request(ApprovalKind.DesignBasis)));
        Assert.False(await gate.RequestApprovalAsync(Request(ApprovalKind.EndpointSwitch)));
        gate.Mode = ExecutionMode.InteractiveApproval;
        Assert.False(await gate.RequestApprovalAsync(Request(ApprovalKind.DesignBasis)));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task CancellationIsHonoredBeforeYoloAndAfterUserApproval()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => Task.FromResult(true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.RequestApprovalAsync(Request(ApprovalKind.ToolWrite), cancellation.Token));
        using var during = new CancellationTokenSource();
        gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => { during.Cancel(); return Task.FromResult(true); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.RequestApprovalAsync(Request(ApprovalKind.DesignBasis), during.Token));
    }

    [Fact]
    public async Task UnknownKindsAndModesFailClosedWithoutCallingHandler()
    {
        var calls = 0;
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => { calls++; return Task.FromResult(true); });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RequestApprovalAsync(Request((ApprovalKind)99)));
        Assert.Equal("safety.invalidApproval", error.Data["i18nKey"]);
        Assert.Equal("safety.invalidMode", Assert.Throws<InvalidOperationException>(() => gate.Mode = (ExecutionMode)99).Data["i18nKey"]);
        Assert.Equal(ExecutionMode.YoloAutoApprove, gate.Mode);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task HandlerFailureDoesNotBecomeApproval()
    {
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => throw new InvalidOperationException("Approval transport unavailable."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RequestApprovalAsync(Request(ApprovalKind.EndpointSwitch)));
    }

    private static ApprovalRequest Request(ApprovalKind kind) => new("approval-1", kind, "Review this operation", "Confirm the exact operation before execution.");
}
