using MikiRhino.Host.Abstractions;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Owns one synchronous CAD commit batch. Never retain this scope across an await or user interaction.</summary>
public sealed class RhinoTransactionScope : ITransactionScope
{
    private readonly RhinoDoc _document;
    private readonly uint _expectedSerial;
    private readonly string _locale;
    private readonly RhinoTransactionFinalization _finalization;
    private readonly TransactionLifecycle _lifecycle;
    private uint _record;
    private bool _markerAdded;
    private bool _closed;
    private bool _previewOnly;

    internal RhinoTransactionScope(RhinoDoc document, uint expectedSerial, string locale,
        Action? onClosed = null, Action<uint>? onCommitted = null)
    {
        _document = document;
        _expectedSerial = expectedSerial;
        _locale = locale;
        _finalization = new(onCommitted, () => _document.Views.Redraw(), onClosed, locale);
        _lifecycle = new TransactionLifecycle(BeginCore, () => Finish(false), () => Finish(true));
    }

    public bool IsRecording => _record != 0;
    public void Begin(string description) => _lifecycle.Begin(description);
    public void Complete()
    {
        if (_previewOnly) throw HostMessages.Error("host.undoOwnershipLost", _locale);
        _lifecycle.Complete();
    }

    internal static RhinoTransactionScope BeginPreview(RhinoCadHost host, string description)
    {
        // This concrete host always returns its native scope. Mark it before any preview writes.
        var scope = (RhinoTransactionScope)host.BeginTransaction(description);
        scope._previewOnly = true;
        return scope;
    }

    internal static void UndoModeless(RhinoDoc document, uint expectedSerial, bool discardRedo, string locale) =>
        RhinoUndoRollback.Finish(new RollbackDocument(document, expectedSerial, locale), discardRedo, locale);
    public void Dispose()
    {
        Exception? failure = null;
        try { _lifecycle.Dispose(); }
        catch (Exception error) { failure = error; }
        _finalization.Close(failure);
    }

    private void BeginCore(string description)
    {
        RhinoCadHost.RequireDocument(_expectedSerial, _locale);
        if (_closed) throw HostMessages.Error("host.undoOwnershipLost", _locale);
        if (_document.CurrentUndoRecordSerialNumber != 0 || !_document.UndoRecordingEnabled)
            throw HostMessages.Error("host.undoUnavailable", _locale);
        _record = _document.BeginUndoRecord(description);
        if (_record == 0) throw HostMessages.Error("host.undoUnavailable", _locale);
        // A marker makes even a failed/no-op script's record nonempty. Rollback must never undo a prior user action.
        _markerAdded = _document.AddCustomUndoEvent(description, static (_, _) => { });
        if (!_markerAdded) throw HostMessages.Error("host.undoUnavailable", _locale);
    }

    private void Finish(bool rollback)
    {
        if (_closed) return;
        if (RhinoApp.InvokeRequired) throw HostMessages.Error("host.uiThreadRequired", _locale);
        if (!rollback) RhinoCadHost.RequireDocument(_expectedSerial, _locale);
        try
        {
            if (_record == 0) return;
            // Cleanup intentionally addresses the originally bound document even if a programmatic switch occurred.
            // No read or new modeling operation may use this exception to the active-document guard.
            if (RhinoDoc.FromRuntimeSerialNumber(_expectedSerial) != _document ||
                _document.CurrentUndoRecordSerialNumber != _record)
                throw HostMessages.Error("host.undoOwnershipLost", _locale);
            var record = _record;
            if (!_document.EndUndoRecord(record)) throw HostMessages.Error("host.undoCleanupFailed", _locale);
            _record = 0;
            _finalization.RecordEnded(record, rollback);
            if (rollback && _markerAdded)
                RhinoUndoRollback.Finish(new RollbackDocument(_document, _expectedSerial, _locale), _previewOnly, _locale);
        }
        finally
        {
            if (_record == 0)
            {
                _closed = true;
            }
        }
    }

    private sealed class RollbackDocument(RhinoDoc document, uint expectedSerial, string locale) : IRhinoUndoRollbackDocument
    {
        public uint CurrentRecord => document.CurrentUndoRecordSerialNumber;
        public uint NextRecord => document.NextUndoRecordSerialNumber;
        public void RequireBoundDocument()
        {
            if (RhinoApp.InvokeRequired) throw HostMessages.Error("host.uiThreadRequired", locale);
            if (RhinoDoc.FromRuntimeSerialNumber(expectedSerial) != document)
                throw HostMessages.Error("host.undoOwnershipLost", locale);
        }
        public bool Undo() => document.Undo();
        public bool EndRecord(uint record) => document.EndUndoRecord(record);
        public void ClearRedoRecords() => document.ClearRedoRecords();
    }
}
