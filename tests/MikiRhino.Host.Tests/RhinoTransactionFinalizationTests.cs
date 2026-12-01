using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;

namespace MikiRhino.Host.Tests;

public sealed class RhinoTransactionFinalizationTests
{
    [Fact]
    public void ThrowingCommitNotificationCannotTurnAnEndedNativeRecordIntoARollback()
    {
        var actions = new List<string>();
        var finalization = new RhinoTransactionFinalization(record =>
        {
            actions.Add($"notify:{record}"); throw new InvalidOperationException("notification");
        }, () => { actions.Add("redraw"); throw new InvalidOperationException("redraw"); }, () => actions.Add("release"), "en");
        var lifecycle = new TransactionLifecycle(_ => actions.Add("begin"), () =>
        {
            actions.Add("end-native-record"); finalization.RecordEnded(42, rollback: false);
        }, () => actions.Add("rollback"));
        lifecycle.Begin("graph"); lifecycle.Complete();
        Assert.Equal(new[] { "begin", "end-native-record" }, actions);
        lifecycle.Dispose();
        var failure = Assert.Throws<AggregateException>(() => finalization.Close());
        Assert.Equal("host.undoCleanupFailed", failure.Data["i18nKey"]);
        Assert.Equal(new[] { "notification", "redraw" }, failure.InnerExceptions.Select(error => error.Message));
        finalization.Close(); lifecycle.Dispose();
        Assert.Equal(new[] { "begin", "end-native-record", "notify:42", "redraw", "release" }, actions);
    }

    [Fact]
    public void RollbackRedrawAndReleaseAreAttemptedOnceWithoutCommitNotification()
    {
        var actions = new List<string>();
        var finalization = new RhinoTransactionFinalization(_ => actions.Add("commit"), () => actions.Add("redraw"), () => actions.Add("release"), "en");
        finalization.RecordEnded(42, rollback: true); finalization.Close(); finalization.Close();
        Assert.Equal(new[] { "redraw", "release" }, actions);
    }

    [Fact]
    public void FailedRollbackRetainsItsPrimaryErrorWhileStillReleasingTheHost()
    {
        var primary = new InvalidOperationException("rollback");
        var released = 0;
        var finalization = new RhinoTransactionFinalization(null, () => { }, () =>
        {
            released++; throw new InvalidOperationException("release");
        }, "en");
        var failure = Assert.Throws<AggregateException>(() => finalization.Close(primary));
        Assert.Same(primary, failure.InnerExceptions[0]); Assert.Equal(2, failure.InnerExceptions.Count);
        finalization.Close(); Assert.Equal(1, released);
    }
}
