namespace MikiRhino.Host.Abstractions;

/// <summary>
/// UI-thread receipt ledger. Each entry must match an observed native end-record event.
/// Any external record, manual undo/redo, purge, or document mutation invalidates the entire turn.
/// No serial arithmetic: a next-record counter is only an additional freshness check.
/// </summary>
public sealed class LastTurnUndoGuard
{
    private readonly List<uint> _records = [];
    private uint _document;
    private uint _latestObserved;
    private uint _nextAfterCompletion;
    private bool _valid;
    private bool _completed;
    private bool _changed;

    public void Begin(uint document)
    {
        _records.Clear(); _document = document; _latestObserved = 0; _completed = false; _changed = false; _valid = document != 0;
    }
    public void ObserveRecordEnded(uint record) { if (_valid) _latestObserved = record; }
    public void RecordCommitted(uint document, uint record, bool changed)
    {
        if (!_valid || _completed || document != _document || record == 0 || record != _latestObserved || _records.Contains(record)) { Invalidate(); return; }
        _records.Add(record); _changed |= changed;
    }
    public void Complete(bool completed, uint nextRecord)
    {
        _completed = completed; _nextAfterCompletion = nextRecord;
        if (!completed || nextRecord == 0) Invalidate();
    }
    public void Invalidate() { _valid = false; _completed = false; }
    public bool CanUndo(uint document, uint currentRecord, uint nextRecord, bool undoEnabled) =>
        _valid && _completed && _changed && _records.Count > 0 && document == _document && currentRecord == 0 &&
        undoEnabled && nextRecord == _nextAfterCompletion && _latestObserved == _records[^1];

    /// <summary>One attempt only. Every successful pop must report the exact expected native undo event.</summary>
    public int Undo(uint document, uint currentRecord, uint nextRecord, bool undoEnabled, Func<uint, bool> undoExpected)
    {
        if (!CanUndo(document, currentRecord, nextRecord, undoEnabled)) return 0;
        _completed = false;
        var count = 0;
        try
        {
            foreach (var record in _records.AsEnumerable().Reverse())
            {
                if (!_valid || _latestObserved != record || !undoExpected(record)) break;
                count++;
                _latestObserved = count < _records.Count ? _records[_records.Count - count - 1] : 0;
            }
            return count == _records.Count && _valid ? count : -count - 1; // Negative means incomplete, including zero successful pops.
        }
        finally { Invalidate(); }
    }
}
