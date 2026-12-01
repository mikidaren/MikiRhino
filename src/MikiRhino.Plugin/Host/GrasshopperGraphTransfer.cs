namespace MikiRhino.Plugin.Host;

/// <summary>GH's public MergeDocument can throw after changing either table. Its return is the ownership boundary.</summary>
internal sealed class GrasshopperGraphTransfer
{
    private bool _started;
    private bool _originalsMoved;

    public void Replace(Action captureIndependentCopy, Action moveOriginals, Action installCandidate)
    {
        captureIndependentCopy();
        _started = true;
        moveOriginals();
        _originalsMoved = true;
        installCandidate();
    }

    public void Restore(Action clear, Action restoreMovedOriginals, Action restoreIndependentCopy, Action verify)
    {
        if (!_started) return;
        Exception? first = null;
        if (_originalsMoved)
        {
            try { clear(); restoreMovedOriginals(); verify(); return; }
            catch (Exception error) { first = error; }
        }
        // The partial first transfer may still share original object instances and wire lists with
        // the active document. Its backup must never be used to recover this state.
        try { clear(); restoreIndependentCopy(); verify(); }
        catch (Exception error) when (first is not null) { throw new AggregateException(first, error); }
    }
}
