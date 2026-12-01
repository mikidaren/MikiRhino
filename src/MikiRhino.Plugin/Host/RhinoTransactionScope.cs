using MikiRhino.Host.Abstractions;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>One lazily opened undo record shared by all modifying tools in a modal modeling turn.</summary>
public sealed class RhinoTransactionScope : ITransactionScope
{
    private readonly RhinoDoc _document;
    private readonly uint _expectedSerial;
    private readonly string _locale;
    private readonly Action? _onClosed;
    private readonly bool _lazy;
    private readonly TransactionLifecycle _lifecycle;
    private uint _record;
    private bool _markerAdded;
    private int _nested;
    private string _description = string.Empty;
    private bool _closed;
    private bool _released;

    internal RhinoTransactionScope(RhinoDoc document, uint expectedSerial, string locale,
        bool lazy = false, Action? onClosed = null)
    {
        _document = document;
        _expectedSerial = expectedSerial;
        _locale = locale;
        _onClosed = onClosed;
        _lazy = lazy;
        _lifecycle = new TransactionLifecycle(BeginCore, () => Finish(false), () => Finish(true));
    }

    public bool IsRecording => _record != 0;
    public void Begin(string description) => _lifecycle.Begin(description);
    public void Complete() => _lifecycle.Complete();
    public void Dispose()
    {
        try { _lifecycle.Dispose(); }
        finally
        {
            if (!_released) { _released = true; _onClosed?.Invoke(); }
        }
    }

    internal ITransactionScope BeginNested(string description)
    {
        var entered = false;
        var nested = new TransactionLifecycle(_ =>
        {
            EnsureRecord();
            _nested++;
            entered = true;
        }, () =>
        {
            GuardOwnership();
            _nested--;
            entered = false;
        }, () =>
        {
            if (entered) { _nested--; entered = false; }
            // Poison this turn but retain host ownership until the outer caller disposes it.
            _lifecycle.Dispose();
        });
        nested.Begin(description);
        return nested;
    }

    private void BeginCore(string description)
    {
        RhinoCadHost.RequireDocument(_expectedSerial, _locale);
        _description = description;
        if (!_lazy) EnsureRecord();
    }

    private void EnsureRecord()
    {
        if (_closed) throw HostMessages.Error("host.undoOwnershipLost", _locale);
        RhinoCadHost.RequireDocument(_expectedSerial, _locale);
        if (_record != 0) { GuardOwnership(); return; }
        if (_document.CurrentUndoRecordSerialNumber != 0 || !_document.UndoRecordingEnabled)
            throw HostMessages.Error("host.undoUnavailable", _locale);
        _record = _document.BeginUndoRecord(_description);
        if (_record == 0) throw HostMessages.Error("host.undoUnavailable", _locale);
        // A marker makes even a failed/no-op script's record nonempty. Rollback must never undo a prior user action.
        _markerAdded = _document.AddCustomUndoEvent(_description, static (_, _) => { });
        if (!_markerAdded) throw HostMessages.Error("host.undoUnavailable", _locale);
    }

    private void GuardOwnership()
    {
        RhinoCadHost.RequireDocument(_expectedSerial, _locale);
        if (_record == 0 || _document.CurrentUndoRecordSerialNumber != _record)
            throw HostMessages.Error("host.undoOwnershipLost", _locale);
    }

    private void Finish(bool rollback)
    {
        if (_closed) return;
        if (_nested != 0) throw HostMessages.Error("host.transactionActive", _locale);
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
            if (rollback && _markerAdded && !_document.Undo()) throw HostMessages.Error("host.undoCleanupFailed", _locale);
            _document.Views.Redraw();
        }
        finally
        {
            if (_record == 0)
            {
                _closed = true;
            }
        }
    }
}
