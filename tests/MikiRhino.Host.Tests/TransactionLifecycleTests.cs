using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class TransactionLifecycleTests
{
    [Fact]
    public void CompletedScopeCommitsExactlyOnce()
    {
        var actions = new List<string>();
        using var scope = Create(actions);
        scope.Begin("turn"); scope.Complete(); scope.Dispose(); scope.Dispose();
        Assert.Equal(new[] { "begin:turn", "commit" }, actions);
    }

    [Fact]
    public void UncompletedScopeRollsBackExactlyOnce()
    {
        var actions = new List<string>();
        using var scope = Create(actions);
        scope.Begin("turn"); scope.Dispose(); scope.Dispose();
        Assert.Equal(new[] { "begin:turn", "rollback" }, actions);
    }

    [Fact]
    public void UnstartedScopeDoesNotTouchBackend()
    {
        var actions = new List<string>();
        Create(actions).Dispose();
        Assert.Empty(actions);
    }

    [Fact]
    public void ExceptionAndCancellationUnwindRollback()
    {
        var actions = new List<string>();
        Assert.Throws<OperationCanceledException>((Action)(() =>
        {
            using var scope = Create(actions);
            scope.Begin("turn");
            throw new OperationCanceledException();
        }));
        Assert.Equal(new[] { "begin:turn", "rollback" }, actions);
    }

    [Fact]
    public void BeginFailureAttemptsCleanupWithoutDoubleRollback()
    {
        int cleaned = 0;
        using var scope = new TransactionLifecycle(_ => throw new InvalidOperationException("begin"), () => { }, () => cleaned++);
        Assert.Throws<InvalidOperationException>(() => scope.Begin("turn"));
        scope.Dispose();
        Assert.Equal(1, cleaned);
    }

    [Fact]
    public void CommitFailureRollsBackAndRemainsDisposed()
    {
        int cleaned = 0;
        using var scope = new TransactionLifecycle(_ => { }, () => throw new InvalidOperationException("commit"), () => cleaned++);
        scope.Begin("turn");
        Assert.Throws<InvalidOperationException>(scope.Complete);
        scope.Dispose();
        Assert.Equal(1, cleaned);
        Assert.Throws<InvalidOperationException>(scope.Complete);
    }

    [Fact]
    public void CleanupFailureIsVisibleAndNeverRepeated()
    {
        int attempts = 0;
        var scope = new TransactionLifecycle(_ => { }, () => { }, () => { attempts++; throw new InvalidOperationException("rollback"); });
        scope.Begin("turn");
        Assert.Throws<InvalidOperationException>(scope.Dispose);
        scope.Dispose();
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void LifecycleRejectsReentryAndEmptyDescription()
    {
        using var scope = Create([]);
        Assert.Throws<InvalidOperationException>(scope.Complete);
        Assert.Throws<InvalidOperationException>(() => scope.Begin(" "));
        scope.Begin("turn");
        Assert.Throws<InvalidOperationException>(() => scope.Begin("again"));
        scope.Complete();
        Assert.Throws<InvalidOperationException>(scope.Complete);
        scope.Dispose();
        Assert.Throws<InvalidOperationException>(() => scope.Begin("again"));
    }

    private static TransactionLifecycle Create(List<string> actions) => new(
        description => actions.Add("begin:" + description), () => actions.Add("commit"), () => actions.Add("rollback"));
}
