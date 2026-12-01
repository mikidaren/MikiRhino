using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;

namespace MikiRhino.Host.Tests;

public sealed class ParameterPreviewFinalizationTests
{
    [Fact]
    public void RollsBackAndVerifiesBeforePublishingThePreparedGeometryWithoutCompletingTheTransaction()
    {
        var events = new List<string>();
        var scope = new Scope(() => events.Add("rollback"));
        ParameterPreviewFinalization.Finish(scope, () => events.Add("verify"), () => events.Add("publish"), default);
        Assert.Equal(new[] { "rollback", "verify", "publish" }, events);
        Assert.Equal(0, scope.Commits);
    }

    [Theory]
    [InlineData("rollback")]
    [InlineData("verify")]
    public void DoesNotPublishAnUnverifiedCandidate(string failAt)
    {
        var published = false;
        var scope = new Scope(() => { if (failAt == "rollback") throw new InvalidOperationException("rollback"); });
        Assert.Throws<InvalidOperationException>(() => ParameterPreviewFinalization.Finish(scope,
            () => { if (failAt == "verify") throw new InvalidOperationException("verify"); }, () => published = true, default));
        Assert.False(published);
        Assert.Equal(0, scope.Commits);
    }

    [Fact]
    public void CancellationAfterRollbackPreventsPublishingTheCandidate()
    {
        using var cancellation = new CancellationTokenSource();
        var scope = new Scope(cancellation.Cancel);
        var verified = false; var published = false;
        Assert.Throws<OperationCanceledException>(() => ParameterPreviewFinalization.Finish(scope,
            () => verified = true, () => published = true, cancellation.Token));
        Assert.False(verified);
        Assert.False(published);
        Assert.Equal(0, scope.Commits);
    }

    private sealed class Scope(Action rollback) : ITransactionScope
    {
        public int Commits { get; private set; }
        public void Begin(string description) => throw new NotSupportedException();
        public void Complete() => Commits++;
        public void Dispose() => rollback();
    }
}
