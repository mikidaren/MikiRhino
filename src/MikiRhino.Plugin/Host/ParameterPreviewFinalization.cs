using MikiRhino.Host.Abstractions;

namespace MikiRhino.Plugin.Host;

/// <summary>Publishes a prepared preview only after its synchronous Rhino rollback has been verified.</summary>
internal static class ParameterPreviewFinalization
{
    internal static void Finish(ITransactionScope transaction, Action verifyRollback, Action publishPreview, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Dispose();
        cancellationToken.ThrowIfCancellationRequested();
        verifyRollback();
        cancellationToken.ThrowIfCancellationRequested();
        publishPreview();
    }
}
