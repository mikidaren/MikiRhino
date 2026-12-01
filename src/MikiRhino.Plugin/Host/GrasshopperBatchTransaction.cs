using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

/// <summary>Synchronous batch ordering shared by the native adapter and portable lifecycle contract tests.</summary>
internal static class GrasshopperBatchTransaction
{
    internal static T Execute<T>(ITransactionScope transaction, Action<Action> whileDisabled, Action validate,
        Action apply, Action solve, Func<(T Committed, T FinalizationFailed)> readback, Action publishUndo, Action rollbackGrasshopper,
        Action verifyRollback, CancellationToken cancellationToken, string locale)
    {
        var committed = false;
        var disposalAttempted = false;
        var finalizationFailed = false;
        (T Committed, T FinalizationFailed) results = default!;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            validate();
            whileDisabled(apply);
            validate();
            cancellationToken.ThrowIfCancellationRequested();
            solve();
            validate();
            cancellationToken.ThrowIfCancellationRequested();
            // Prepare both bounded responses before commit. No serialization or readback may fail afterward.
            results = readback();
            cancellationToken.ThrowIfCancellationRequested();
            publishUndo();
            validate();
            cancellationToken.ThrowIfCancellationRequested();
            whileDisabled(() =>
            {
                transaction.Complete();
                committed = true; // This precedes whileDisabled's possibly failing Enabled restoration.
            });
        }
        catch (Exception failure)
        {
            if (committed) finalizationFailed = true;
            else
            {
                try
                {
                    whileDisabled(() =>
                    {
                        // Rhino undo notifications must not re-execute the graph being restored.
                        try { rollbackGrasshopper(); }
                        finally { disposalAttempted = true; transaction.Dispose(); }
                        verifyRollback();
                    });
                }
                catch (Exception cleanup)
                {
                    // A failure entering the disabled scope must not abandon an open Rhino record.
                    if (!disposalAttempted)
                    {
                        try { disposalAttempted = true; transaction.Dispose(); }
                        catch (Exception disposal) { cleanup = new AggregateException(cleanup, disposal); }
                    }
                    var combined = new AggregateException(GhI18n.Text("gh.rollbackFailed", locale), failure, cleanup);
                    combined.Data["i18nKey"] = "gh.rollbackFailed";
                    throw combined;
                }
                throw;
            }
        }
        finally
        {
            if (committed)
            {
                try { transaction.Dispose(); }
                catch (Exception) { finalizationFailed = true; }
            }
        }
        return finalizationFailed ? results.FinalizationFailed : results.Committed;
    }
}
