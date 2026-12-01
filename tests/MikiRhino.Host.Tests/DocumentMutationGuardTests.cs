using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class DocumentMutationGuardTests
{
    [Fact]
    public void HostEditsAdvancePreviewWithoutMarkingItStale()
    {
        using var guard = Preview();
        using (guard.BeginHostMutation())
        {
            Assert.False(guard.ObserveMutation(42));
            Assert.False(guard.ObserveMutation(42));
        }
        Assert.Equal(2, guard.Revision);
        Assert.Equal(guard.Revision, guard.PreviewRevision);
        Assert.False(guard.UnexpectedManualMutation);
        Assert.True(guard.CanApply);
        guard.RequireUnchanged();
    }

    [Fact]
    public void NestedHostScopesRemainProtectedUntilTheLastScopeEnds()
    {
        using var guard = Preview();
        using (guard.BeginHostMutation())
        {
            using (guard.BeginHostMutation()) Assert.False(guard.ObserveMutation(42));
            Assert.False(guard.ObserveMutation(42));
        }
        Assert.True(guard.ObserveMutation(42));
        Assert.True(guard.UnexpectedManualMutation);
        Assert.False(guard.CanApply);
    }

    [Fact]
    public void ExternalEditBlocksApplyAndHostWritesUntilExplicitReevaluation()
    {
        using var guard = Preview();
        Assert.True(guard.ObserveMutation(42));
        Assert.False(guard.ObserveMutation(42));
        AssertKey("host.mutation.stale", guard.RequireUnchanged);
        AssertKey("host.mutation.stale", () => guard.BeginHostMutation());
        guard.BeginPreview(guard.Revision);
        Assert.False(guard.UnexpectedManualMutation);
        guard.RequireUnchanged();
    }

    [Fact]
    public void ReevaluationCannotAcceptARevisionThatChangedDuringInspection()
    {
        using var guard = Preview();
        var inspectedRevision = guard.Revision;
        guard.ObserveMutation(42);
        AssertKey("host.mutation.stale", () => guard.BeginPreview(inspectedRevision));
        Assert.False(guard.CanApply);
        Assert.True(guard.UnexpectedManualMutation);
    }

    [Fact]
    public void ReevaluationCannotHideAnActiveHostScope()
    {
        using var guard = Preview();
        using var scope = guard.BeginHostMutation();
        AssertKey("host.mutation.activeScope", () => guard.BeginPreview(guard.Revision));
    }

    [Fact]
    public void EventsFromAnotherDocumentDoNotInvalidateTheBoundPreview()
    {
        using var guard = Preview();
        Assert.False(guard.ObserveMutation(7));
        Assert.False(guard.ObserveMutation(0));
        Assert.Equal(0, guard.Revision);
        guard.RequireUnchanged();
    }

    [Fact]
    public void CancellationUnwindsHostScopeBeforeTheNextManualEdit()
    {
        using var guard = Preview();
        Assert.Throws<OperationCanceledException>((Action)(() =>
        {
            using var scope = guard.BeginHostMutation();
            Assert.False(guard.ObserveMutation(42));
            throw new OperationCanceledException();
        }));
        Assert.True(guard.ObserveMutation(42));
        AssertKey("host.mutation.stale", guard.RequireUnchanged);
    }

    [Fact]
    public void ScopeDisposalIsIdempotentAndDoesNotHideLaterManualEdits()
    {
        using var guard = Preview();
        var scope = guard.BeginHostMutation();
        scope.Dispose();
        scope.Dispose();
        Assert.True(guard.ObserveMutation(42));
    }

    [Fact]
    public void RollbackEventsStayHostOwnedWhileEarlierCommittedBatchesRemain()
    {
        using var guard = Preview();
        var changes = new List<string>();
        using (guard.BeginHostMutation())
        using (var batch = new TransactionLifecycle(_ => { }, () => changes.Add("committed"), () => changes.Add("rolled back")))
        {
            batch.Begin("first batch");
            guard.ObserveMutation(42);
            batch.Complete();
        }
        using (guard.BeginHostMutation())
        using (var batch = new TransactionLifecycle(_ => { }, () => { }, () =>
        {
            changes.Add("current batch rolled back");
            Assert.False(guard.ObserveMutation(42));
        }))
        {
            batch.Begin("failed batch");
            guard.ObserveMutation(42);
        }
        Assert.True(guard.ObserveMutation(42));
        Assert.Equal(new[] { "committed", "current batch rolled back" }, changes);
        AssertKey("host.mutation.stale", guard.RequireUnchanged);
    }

    [Fact]
    public void ApplyRequiresAnEvaluatedPreview()
    {
        using var guard = new DocumentMutationGuard(42);
        Assert.False(guard.PreviewPending);
        Assert.False(guard.CanApply);
        AssertKey("host.mutation.noPreview", guard.RequireUnchanged);
        guard.ObserveMutation(42);
        guard.BeginPreview(guard.Revision);
        guard.RequireUnchanged();
    }

    [Fact]
    public void DisposalFailsClosedAndAllowsAnOutstandingScopeToUnwind()
    {
        var guard = Preview();
        var scope = guard.BeginHostMutation();
        guard.Dispose();
        guard.Dispose();
        scope.Dispose();
        Assert.False(guard.CanApply);
        AssertKey("host.mutation.disposed", guard.RequireUnchanged);
        AssertKey("host.mutation.disposed", () => guard.BeginPreview(0));
        AssertKey("host.mutation.disposed", () => guard.BeginHostMutation());
        AssertKey("host.mutation.disposed", () => guard.ObserveMutation(42));
    }

    [Fact]
    public void GuardRequiresAnExplicitNonzeroDocumentBinding() =>
        AssertKey("host.mutation.invalidDocument", () => new DocumentMutationGuard(0));

    private static DocumentMutationGuard Preview()
    {
        var guard = new DocumentMutationGuard(42);
        guard.BeginPreview(guard.Revision);
        return guard;
    }

    private static void AssertKey(string key, Action action) =>
        Assert.Equal(key, Assert.Throws<InvalidOperationException>(action).Data["i18nKey"]);
}
