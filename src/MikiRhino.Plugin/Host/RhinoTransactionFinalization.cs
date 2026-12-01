using System.Runtime.ExceptionServices;

namespace MikiRhino.Plugin.Host;

/// <summary>Runs fallible notifications only after the native record's irreversible end has returned.</summary>
internal sealed class RhinoTransactionFinalization(Action<uint>? committed, Action redraw, Action? release, string locale)
{
    private uint _committedRecord;
    private bool _ended;
    private bool _closed;

    // This method must not invoke callbacks or allocate after EndUndoRecord succeeds.
    internal void RecordEnded(uint record, bool rollback)
    {
        _ended = true;
        if (!rollback) _committedRecord = record;
    }

    internal void Close(Exception? primary = null)
    {
        var failures = new List<Exception>();
        void Attempt(Action? action)
        {
            try { action?.Invoke(); }
            catch (Exception error) { failures.Add(error); }
        }
        if (!_closed)
        {
            _closed = true;
            if (_committedRecord != 0) Attempt(() => committed?.Invoke(_committedRecord));
            if (_ended) Attempt(redraw);
            Attempt(release);
        }
        if (failures.Count > 0)
        {
            if (primary is not null) failures.Insert(0, primary);
            var error = new AggregateException(HostMessages.Text("host.undoCleanupFailed", locale), failures);
            error.Data["i18nKey"] = "host.undoCleanupFailed";
            throw error;
        }
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
    }
}
