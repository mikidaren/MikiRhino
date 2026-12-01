using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

/// <summary>
/// Tracks document revisions on the host's owning thread. A host mutation scope must cover
/// only synchronous CAD execution and its rollback; never retain it across an await or approval.
/// </summary>
public sealed class DocumentMutationGuard : IDisposable
{
    private readonly string _locale;
    private int _hostMutationDepth;
    private bool _disposed;

    public uint DocumentSerial { get; }
    public long Revision { get; private set; }
    public long PreviewRevision { get; private set; }
    public bool PreviewPending { get; private set; }
    public bool UnexpectedManualMutation { get; private set; }
    public bool CanApply => !_disposed && PreviewPending && !UnexpectedManualMutation && PreviewRevision == Revision;

    public DocumentMutationGuard(uint documentSerial, string locale = "en")
    {
        if (documentSerial == 0) throw HostI18n.Error("host.mutation.invalidDocument", locale);
        DocumentSerial = documentSerial;
        _locale = locale;
    }

    /// <summary>Accepts only the revision used for an explicit, fresh evaluation of the document.</summary>
    public void BeginPreview(long evaluatedRevision)
    {
        RequireAlive();
        if (_hostMutationDepth != 0) throw HostI18n.Error("host.mutation.activeScope", _locale);
        if (evaluatedRevision != Revision) throw HostI18n.Error("host.mutation.stale", _locale);
        PreviewRevision = evaluatedRevision;
        UnexpectedManualMutation = false;
        PreviewPending = true;
    }

    public IDisposable BeginHostMutation()
    {
        RequireAlive();
        if (PreviewPending) RequireUnchanged();
        _hostMutationDepth++;
        return new HostMutation(this);
    }

    /// <returns>True exactly when this event first invalidates an evaluated preview.</returns>
    public bool ObserveMutation(uint documentSerial)
    {
        RequireAlive();
        if (documentSerial != DocumentSerial) return false;
        Revision++;
        if (!PreviewPending) return false;
        if (_hostMutationDepth > 0)
        {
            PreviewRevision = Revision;
            return false;
        }
        var first = !UnexpectedManualMutation;
        UnexpectedManualMutation = true;
        return first;
    }

    public void RequireUnchanged()
    {
        RequireAlive();
        if (!PreviewPending) throw HostI18n.Error("host.mutation.noPreview", _locale);
        if (!CanApply) throw HostI18n.Error("host.mutation.stale", _locale);
    }

    public void Dispose()
    {
        _disposed = true;
        PreviewPending = false;
    }

    private void RequireAlive()
    {
        if (_disposed) throw HostI18n.Error("host.mutation.disposed", _locale);
    }

    private sealed class HostMutation(DocumentMutationGuard owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner._hostMutationDepth--;
        }
    }
}
