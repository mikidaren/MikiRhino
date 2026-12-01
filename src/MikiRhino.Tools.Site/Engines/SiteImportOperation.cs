using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

/// <summary>Orders consent, bounded input, and a document-checked commit. No transaction spans an await.</summary>
public static class SiteImportOperation
{
    public static async Task<(bool Approved, T? Result)> RunAsync<T>(
        Func<CancellationToken, Task<bool>> approve,
        Func<CancellationToken, Task<SiteContextModel>> read,
        Func<SiteContextModel, CancellationToken, Task<T>> commit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approve);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(commit);
        cancellationToken.ThrowIfCancellationRequested();
        if (!await approve(cancellationToken).ConfigureAwait(false)) return (false, default);
        cancellationToken.ThrowIfCancellationRequested();
        var model = await read(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // Commit owns its final identity/drift check and one synchronous native Undo batch.
        // Do not turn a successfully completed batch into a cancellation after it returns.
        return (true, await commit(model, cancellationToken).ConfigureAwait(false));
    }
}
