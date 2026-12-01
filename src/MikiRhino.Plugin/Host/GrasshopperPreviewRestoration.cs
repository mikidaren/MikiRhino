using System.Runtime.ExceptionServices;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

/// <summary>
/// Re-evaluates the restored graph inside a second rollback-only native transaction.
/// Cleanup deliberately ignores caller cancellation. One solve is allowed, but its duration
/// and a third-party component's private or external side effects cannot be bounded here.
/// </summary>
internal static class GrasshopperPreviewRestoration
{
    internal static void Execute(ITransactionScope transaction, Action<Action> whileDisabled,
        Action evaluateOriginal, Action restoreGrasshopperAfterFailure, Action verifyRestored, string locale)
    {
        Exception? failure = null;
        var disposalAttempted = false;
        try { evaluateOriginal(); }
        catch (Exception error) { failure = error; }

        try
        {
            whileDisabled(() =>
            {
                try { if (failure is not null) restoreGrasshopperAfterFailure(); }
                finally { disposalAttempted = true; transaction.Dispose(); }
                verifyRestored();
            });
        }
        catch (Exception cleanup)
        {
            if (!disposalAttempted)
            {
                try { disposalAttempted = true; transaction.Dispose(); }
                catch (Exception disposal) { cleanup = new AggregateException(cleanup, disposal); }
            }
            var combined = new AggregateException(GhI18n.Text("gh.rollbackFailed", locale),
                failure is null ? [cleanup] : [failure, cleanup]);
            combined.Data["i18nKey"] = "gh.rollbackFailed";
            throw combined;
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
