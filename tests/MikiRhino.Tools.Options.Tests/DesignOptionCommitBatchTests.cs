using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Options.Engines;

namespace MikiRhino.Tools.Options.Tests;

public sealed class DesignOptionCommitBatchTests
{
    [Theory]
    [InlineData("exception")] [InlineData("cancel")] [InlineData("receipt")]
    public void FailedBatchRollsBackOnlyOwnedAdditionsAndLeavesSourceObjects(string failure)
    {
        var objects = new HashSet<string> { "user-source-A", "user-source-B" }; var baseline = objects.ToArray();
        var commits = 0; var rollbacks = 0;
        using var cancellation = new CancellationTokenSource();
        var transaction = new TransactionLifecycle(_ => { }, () => commits++, () => { rollbacks++; objects.Clear(); objects.UnionWith(baseline); });
        transaction.Begin("Option B");
        ToolCallResult Mutate()
        {
            objects.Add("owned-winner-copy");
            if (failure == "exception") throw new IOException();
            if (failure == "cancel") cancellation.Cancel();
            return new(failure != "receipt", "{}");
        }
        if (failure == "receipt") Assert.False(DesignOptionCommitBatch.Execute(transaction, Mutate, cancellation.Token).Success);
        else if (failure == "cancel") Assert.Throws<OperationCanceledException>(() => DesignOptionCommitBatch.Execute(transaction, Mutate, cancellation.Token));
        else Assert.Throws<IOException>(() => DesignOptionCommitBatch.Execute(transaction, Mutate, cancellation.Token));
        Assert.Equal(0, commits); Assert.Equal(1, rollbacks); Assert.Equal(baseline.Order(), objects.Order());
    }

    [Fact]
    public void CompletedBatchUsesOneCommitAndRetainsReceiptAfterLateCancellation()
    {
        using var cancellation = new CancellationTokenSource(); var commits = 0; var rollbacks = 0;
        var transaction = new TransactionLifecycle(_ => { }, () => { commits++; cancellation.Cancel(); }, () => rollbacks++);
        transaction.Begin("Commit option");
        var store = DesignOptionStoreTests.Store(); store.Preview("set-1", "option-B", DesignOptionStoreTests.Binding);
        var result = DesignOptionOperation.Execute(store, "set-1", "option-B", DesignOptionStoreTests.Binding, true,
            _ => DesignOptionCommitBatch.Execute(transaction, () => new(true, "{}"), cancellation.Token), cancellation.Token);
        Assert.True(result.Success); Assert.True(store.Get("set-1").IsResolved); Assert.Equal(1, commits); Assert.Equal(0, rollbacks);
    }

    [Fact]
    public void PostCommitNotificationFailureRetainsCompletedReceiptWithDiagnostic()
    {
        var transaction = new FailingFinalization();
        var result = DesignOptionCommitBatch.Execute(transaction, () => new(true, "{\"readback\":true}"));
        Assert.True(transaction.Committed); Assert.True(result.Success); Assert.Contains("options.finalization", result.ContentText);
        Assert.Contains("readback", result.ContentText);
    }

    [Fact]
    public async Task ManualCommitConsentDoesNotOpenATransactionAcrossTheAwait()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0; var validations = 0;
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (request, _) =>
        { Assert.Equal(ApprovalKind.DestructiveChange, request.Kind); Assert.False(request.NonBypassable); Assert.Equal(0, writes); entered.SetResult(); return answer.Task; });
        var operation = ParameterApplyOperation.RunAsync(true, gate, "Commit option B", "Reviewed option B",
            _ => { validations++; return Task.CompletedTask; }, _ => { writes++; return Task.FromResult(true); });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(0, writes); answer.SetResult(false);
        Assert.False((await operation).Approved); Assert.Equal(0, writes); Assert.Equal(1, validations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task YoloCommitsAtomicallyWithoutPromptButStillRejectsStaleDocumentRevision(bool stale)
    {
        var store = DesignOptionStoreTests.Store();
        var binding = DesignOptionStoreTests.Binding;
        store.Preview("set-1", "option-B", binding);
        var validations = 0; var begins = 0; var commits = 0; var rollbacks = 0;
        var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) =>
        { approvals.Add(request); return Task.FromResult(false); });
        var operation = ParameterApplyOperation.RunAsync(true, gate, "Commit", "Option B",
            _ =>
            {
                store.Require("set-1", "option-B", binding, true);
                validations++;
                if (stale) binding = binding with { DocumentRevision = "scene-v2" };
                return Task.CompletedTask;
            },
            token =>
            {
                var transaction = new TransactionLifecycle(_ => begins++, () => commits++, () => rollbacks++);
                transaction.Begin("Commit option B");
                var receipt = DesignOptionOperation.Execute(store, "set-1", "option-B", binding, true,
                    _ => DesignOptionCommitBatch.Execute(transaction, () => new(true, "{}"), token), token);
                return Task.FromResult(receipt);
            });
        if (stale)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => operation);
            Assert.Equal(1, validations);
            Assert.Equal(0, begins); Assert.Equal(0, commits); Assert.Equal(0, rollbacks);
            Assert.False(store.Get("set-1").IsResolved);
        }
        else
        {
            var result = await operation;
            Assert.True(result.Approved); Assert.True(result.Result!.Success);
            Assert.Equal(2, validations);
            Assert.Equal(1, begins); Assert.Equal(1, commits); Assert.Equal(0, rollbacks);
            Assert.True(store.Get("set-1").IsResolved);
        }
        Assert.Empty(approvals);
        Assert.False(await gate.RequestApprovalAsync(new("endpoint", ApprovalKind.EndpointSwitch, "Switch endpoint", "New provider")));
        var endpoint = Assert.Single(approvals);
        Assert.Equal(ApprovalKind.EndpointSwitch, endpoint.Kind);
        Assert.True(endpoint.NonBypassable);
    }

    [Fact]
    public async Task RevisionChangeDuringApprovalPreventsTheNativeBatch()
    {
        var store = DesignOptionStoreTests.Store(); var binding = DesignOptionStoreTests.Binding; var writes = 0;
        store.Preview("set-1", "option-B", binding);
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) =>
        { binding = binding with { DocumentRevision = "changed while awaiting approval" }; return Task.FromResult(true); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => ParameterApplyOperation.RunAsync(true, gate, "Commit", "Option B",
            _ => { store.Require("set-1", "option-B", binding, true); return Task.CompletedTask; },
            _ => { writes++; return Task.FromResult(true); }));
        Assert.Equal(0, writes); Assert.False(store.Get("set-1").IsResolved);
    }

    private sealed class FailingFinalization : ITransactionScope
    {
        public bool Committed { get; private set; }
        public void Begin(string description) { }
        public void Complete() => Committed = true;
        public void Dispose() => throw new IOException("notification failure");
    }
}
