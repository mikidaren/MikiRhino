using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;

namespace MikiRhino.Tools.Grasshopper.Tests;

/// <summary>Tests the production coordinator with host callbacks; these are not Rhino runtime smoke tests.</summary>
public sealed class GrasshopperBatchTransactionTests
{
    [Fact]
    public void AppliesTheWholeBatchWhileDisabledThenSolvesAndCommitsOnce()
    {
        var state = new State();
        Assert.Same(state.CommittedResult, state.Execute());
        Assert.Equal(new[] { "apply", "solve", "readback", "publish", "commit" }, state.Events);
        Assert.True(state.Enabled);
        Assert.True(state.GraphChanged);
        Assert.True(state.CadChanged);
        Assert.Equal(1, state.Commits);
        Assert.Equal(0, state.Rollbacks);
    }

    [Theory]
    [InlineData("apply")]
    [InlineData("solve")]
    [InlineData("readback")]
    [InlineData("publish")]
    [InlineData("commit")]
    public void RollsBackBothOwnedSnapshotsAtEveryFailureBoundary(string failAt)
    {
        var state = new State { FailAt = failAt };
        var exception = Assert.Throws<InvalidOperationException>(() => state.Execute());
        Assert.Equal(failAt, exception.Message);
        Assert.False(state.GraphChanged);
        Assert.False(state.CadChanged);
        Assert.True(state.Enabled);
        Assert.Equal(1, state.Rollbacks);
        Assert.Equal(new[] { "rollback-gh", "rollback-rhino", "verify-rollback" }, state.Events.TakeLast(3));
        if (failAt == "apply") Assert.DoesNotContain("solve", state.Events);
    }

    [Fact]
    public void CancellationAfterWritesRollsBackBeforeAnyScriptCanSolve()
    {
        using var cancellation = new CancellationTokenSource();
        var state = new State { AfterApply = cancellation.Cancel };
        Assert.Throws<OperationCanceledException>(() => state.Execute(cancellation.Token));
        Assert.DoesNotContain("solve", state.Events);
        Assert.DoesNotContain("publish", state.Events);
        Assert.False(state.GraphChanged);
        Assert.False(state.CadChanged);
        Assert.True(state.Enabled);
    }

    [Fact]
    public void RevalidatesDocumentIdentityAfterSolveBeforeReadbackOrCommit()
    {
        var state = new State { AfterSolve = () => throw new InvalidOperationException("document changed") };
        Assert.Throws<InvalidOperationException>(() => state.Execute());
        Assert.DoesNotContain("readback", state.Events);
        Assert.DoesNotContain("publish", state.Events);
        Assert.False(state.GraphChanged);
        Assert.False(state.CadChanged);
    }

    [Fact]
    public void CleanupFailureIsReportedAndStillRollsBackRhinoWhileTheGraphIsDisabled()
    {
        var state = new State { FailAt = "solve", FailRollback = true };
        var error = Assert.Throws<AggregateException>(() => state.Execute());
        Assert.Equal("gh.rollbackFailed", error.Data["i18nKey"]);
        Assert.Contains(error.InnerExceptions, item => item.Message == "solve");
        Assert.Contains(error.InnerExceptions, item => item.Message == "GH undo failed");
        Assert.False(state.CadChanged);
        Assert.True(state.Enabled);
        Assert.Equal(1, state.Rollbacks);
    }

    [Fact]
    public void AFalseRestorationReadbackIsNeverReportedAsSuccessfulRollback()
    {
        var state = new State { FailAt = "readback", FailVerification = true };
        var error = Assert.Throws<AggregateException>(() => state.Execute());
        Assert.Equal("gh.rollbackFailed", error.Data["i18nKey"]);
        Assert.Equal(0, state.Commits);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PostCommitRestoreOrDisposeFailurePreservesTheCommittedResultAndCadIds(bool restoreFails, bool disposeFails)
    {
        var state = new State { FailRestoreAfterCommit = restoreFails, FailFinalDispose = disposeFails };
        var result = state.Execute();
        Assert.Same(state.FinalizationResult, result);
        Assert.True(result.Success);
        Assert.Contains("\"applied\":true", result.ContentText);
        Assert.Contains("gh.finalizationFailed", result.ContentText);
        Assert.DoesNotContain("rolledBack", result.ContentText);
        Assert.Same(state.CommittedResult.CreatedIds, result.CreatedIds);
        Assert.Same(state.CommittedResult.ModifiedIds, result.ModifiedIds);
        Assert.Same(state.CommittedResult.DeletedIds, result.DeletedIds);
        Assert.True(state.GraphChanged);
        Assert.True(state.CadChanged);
        Assert.Equal(1, state.Commits);
        Assert.Equal(1, state.Disposals);
        Assert.Equal(0, state.Rollbacks);
        Assert.DoesNotContain("rollback-gh", state.Events);
    }

    [Fact]
    public void RestoreFailureBeforeCommitStillRollsBackTheWholeBatch()
    {
        var state = new State { FailRestoreAfterApply = true };
        Assert.Equal("enabled restoration failed", Assert.Throws<InvalidOperationException>(() => state.Execute()).Message);
        Assert.False(state.GraphChanged);
        Assert.False(state.CadChanged);
        Assert.Equal(0, state.Commits);
        Assert.Equal(1, state.Rollbacks);
        Assert.DoesNotContain("solve", state.Events);
    }

    [Fact]
    public void RepeatedRestoreFailuresBeforeCommitReportRollbackFailureConservatively()
    {
        var state = new State { FailEveryRestore = true };
        var exception = Assert.Throws<AggregateException>(() => state.Execute());
        Assert.Equal("gh.rollbackFailed", exception.Data["i18nKey"]);
        Assert.Equal(0, state.Commits);
        Assert.Equal(1, state.Rollbacks);
    }

    [Fact]
    public void CancellationRaisedBySuccessfulCommitDoesNotDiscardTheCommittedResult()
    {
        using var cancellation = new CancellationTokenSource();
        var state = new State { AfterCommit = cancellation.Cancel };
        Assert.Same(state.CommittedResult, state.Execute(cancellation.Token));
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal(1, state.Commits);
        Assert.Equal(0, state.Rollbacks);
        Assert.True(state.GraphChanged);
        Assert.True(state.CadChanged);
    }

    private sealed class State : ITransactionScope
    {
        public bool Enabled { get; private set; } = true;
        public bool GraphChanged { get; private set; }
        public bool CadChanged { get; private set; }
        public int Commits { get; private set; }
        public int Rollbacks { get; private set; }
        public int Disposals { get; private set; }
        public List<string> Events { get; } = [];
        public string? FailAt { get; init; }
        public bool FailRollback { get; init; }
        public bool FailVerification { get; init; }
        public bool FailRestoreAfterCommit { get; init; }
        public bool FailRestoreAfterApply { get; init; }
        public bool FailEveryRestore { get; init; }
        public bool FailFinalDispose { get; init; }
        public Action? AfterApply { get; init; }
        public Action? AfterSolve { get; init; }
        public Action? AfterCommit { get; init; }
        public ToolCallResult CommittedResult { get; } = new(true, "{\"applied\":true}",
            CreatedIds: [Guid.NewGuid()], ModifiedIds: [Guid.NewGuid()], DeletedIds: [Guid.NewGuid()]);
        public ToolCallResult FinalizationResult { get; }
        private bool _disposed;
        private bool _solved;
        private int _restoreCount;

        public State() => FinalizationResult = CommittedResult with
        { ContentText = "{\"applied\":true,\"finalizationDiagnostic\":{\"i18nKey\":\"gh.finalizationFailed\"}}" };

        public ToolCallResult Execute(CancellationToken cancellationToken = default) => GrasshopperBatchTransaction.Execute(this,
            action =>
            {
                var enabled = Enabled;
                try { Enabled = false; action(); }
                finally
                {
                    Enabled = enabled;
                    _restoreCount++;
                    if (FailEveryRestore || FailRestoreAfterCommit && Commits != 0 || FailRestoreAfterApply && _restoreCount == 1)
                        throw new InvalidOperationException("enabled restoration failed");
                }
            },
            () => { Assert.True(Enabled); if (_solved) AfterSolve?.Invoke(); },
            () => { Assert.False(Enabled); GraphChanged = true; Event("apply"); AfterApply?.Invoke(); },
            () => { Assert.True(Enabled); _solved = true; CadChanged = true; Event("solve"); },
            () => { Assert.True(Enabled); Event("readback"); return (CommittedResult, FinalizationResult); },
            () => { Assert.True(Enabled); Event("publish"); },
            () =>
            {
                Assert.False(Enabled);
                Events.Add("rollback-gh");
                if (FailRollback) throw new InvalidOperationException("GH undo failed");
                GraphChanged = false;
            },
            () =>
            {
                Assert.False(Enabled);
                Events.Add("verify-rollback");
                Assert.False(CadChanged);
                if (FailVerification) throw new InvalidOperationException("restoration mismatch");
            }, cancellationToken, "en");

        private void Event(string name) { Events.Add(name); if (FailAt == name) throw new InvalidOperationException(name); }
        public void Begin(string description) => throw new NotSupportedException("The adapter begins the host transaction before coordinating a batch.");
        public void Complete() { Assert.False(Enabled); Event("commit"); Commits++; AfterCommit?.Invoke(); }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Disposals++;
            if (Commits != 0)
            {
                if (FailFinalDispose) throw new InvalidOperationException("committed disposal failed");
                return;
            }
            Assert.False(Enabled);
            Events.Add("rollback-rhino");
            CadChanged = false;
            Rollbacks++;
        }
    }
}
