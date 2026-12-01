using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;

namespace MikiRhino.Tools.Grasshopper.Tests;

/// <summary>Production cleanup coordinator tests; native GH evaluation requires an installed Rhino runtime.</summary>
public sealed class GrasshopperPreviewRestorationTests
{
    [Fact]
    public void OriginalEvaluationBakesAreRolledBackBeforeVerificationWhileSolvedCachesRemain()
    {
        var state = new State();
        state.Execute();
        Assert.Equal(new[] { "evaluate-original", "rollback-rhino", "verify" }, state.Events);
        Assert.True(state.Enabled);
        Assert.True(state.OriginalDisplayEvaluated);
        Assert.False(state.BakedGeometryPresent);
        Assert.Equal(1, state.Disposals);
        Assert.Equal(0, state.Commits);
    }

    [Fact]
    public void AnEvaluationFailureRestoresThePrivateGhSnapshotAndStillDiscardsNativeBakes()
    {
        var state = new State { FailEvaluation = true };
        var failure = Assert.Throws<InvalidOperationException>(state.Execute);
        Assert.Equal("original solution failed", failure.Message);
        Assert.Equal(new[] { "evaluate-original", "restore-gh", "rollback-rhino", "verify" }, state.Events);
        Assert.False(state.BakedGeometryPresent);
        Assert.False(state.PersistentGraphChanged);
        Assert.True(state.Enabled);
        Assert.Equal(0, state.Commits);
    }

    [Fact]
    public void GhCleanupFailureCannotAbandonTheNativeRollbackTransaction()
    {
        var state = new State { FailEvaluation = true, FailGhRestore = true };
        var failure = Assert.Throws<AggregateException>(state.Execute);
        Assert.Equal("gh.rollbackFailed", failure.Data["i18nKey"]);
        Assert.False(state.BakedGeometryPresent);
        Assert.Equal(1, state.Disposals);
        Assert.True(state.Enabled);
        Assert.DoesNotContain("verify", state.Events);
    }

    [Fact]
    public void VerificationFailureCannotBeReportedAsRestoredDisplay()
    {
        var state = new State { FailVerification = true };
        var failure = Assert.Throws<AggregateException>(state.Execute);
        Assert.Equal("gh.rollbackFailed", failure.Data["i18nKey"]);
        Assert.False(state.BakedGeometryPresent);
        Assert.Equal(1, state.Disposals);
        Assert.Equal(0, state.Commits);
    }

    [Fact]
    public void AFailureEnteringTheDisabledScopeStillClosesTheNativeRecord()
    {
        var state = new State { FailDisable = true };
        var failure = Assert.Throws<AggregateException>(state.Execute);
        Assert.Equal("gh.rollbackFailed", failure.Data["i18nKey"]);
        Assert.False(state.BakedGeometryPresent);
        Assert.Equal(1, state.Disposals);
    }

    [Fact]
    public void NativeRollbackFailureNeverRunsTheSuccessVerification()
    {
        var state = new State { FailDispose = true };
        var failure = Assert.Throws<AggregateException>(state.Execute);
        Assert.Equal("gh.rollbackFailed", failure.Data["i18nKey"]);
        Assert.Equal(1, state.Disposals);
        Assert.DoesNotContain("verify", state.Events);
        Assert.True(state.Enabled);
    }

    private sealed class State : ITransactionScope
    {
        public bool Enabled { get; private set; } = true;
        public bool OriginalDisplayEvaluated { get; private set; }
        public bool BakedGeometryPresent { get; private set; }
        public bool PersistentGraphChanged { get; private set; }
        public bool FailEvaluation { get; init; }
        public bool FailGhRestore { get; init; }
        public bool FailVerification { get; init; }
        public bool FailDisable { get; init; }
        public bool FailDispose { get; init; }
        public int Commits { get; private set; }
        public int Disposals { get; private set; }
        public List<string> Events { get; } = [];

        public void Execute() => GrasshopperPreviewRestoration.Execute(this,
            action =>
            {
                if (FailDisable) throw new InvalidOperationException("disable failed");
                try { Enabled = false; action(); }
                finally { Enabled = true; }
            },
            () =>
            {
                Assert.True(Enabled);
                Events.Add("evaluate-original");
                BakedGeometryPresent = true;
                OriginalDisplayEvaluated = true;
                if (FailEvaluation)
                {
                    PersistentGraphChanged = true;
                    throw new InvalidOperationException("original solution failed");
                }
            },
            () =>
            {
                Assert.False(Enabled);
                Events.Add("restore-gh");
                if (FailGhRestore) throw new InvalidOperationException("GH restore failed");
                PersistentGraphChanged = false;
            },
            () =>
            {
                Assert.False(Enabled);
                Assert.False(BakedGeometryPresent);
                Events.Add("verify");
                if (FailVerification) throw new InvalidOperationException("restoration mismatch");
            }, "en");

        public void Begin(string description) => throw new NotSupportedException();
        public void Complete() => Commits++;
        public void Dispose()
        {
            Assert.True(FailDisable || !Enabled);
            Events.Add("rollback-rhino");
            Disposals++;
            if (FailDispose) throw new InvalidOperationException("native rollback failed");
            BakedGeometryPresent = false;
        }
    }
}
