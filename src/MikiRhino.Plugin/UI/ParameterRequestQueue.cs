namespace MikiRhino.Plugin.UI;

/// <summary>Coalesces waiting previews and revokes every queued request when its UI lifetime ends.</summary>
internal sealed class ParameterRequestQueue
{
    internal readonly record struct Ticket(long Generation, long Sequence, bool Commit);
    private readonly object _sync = new();
    private long _generation;
    private long _sequence;

    internal Ticket Enqueue(bool commit)
    {
        lock (_sync) return new(_generation, ++_sequence, commit);
    }

    internal void CancelPending()
    {
        lock (_sync) { _generation++; _sequence++; }
    }

    internal async Task<IDisposable?> EnterAsync(SemaphoreSlim gate, Ticket ticket)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        lock (_sync)
        {
            if (ticket.Generation == _generation && (ticket.Commit || ticket.Sequence == _sequence))
                return new Permit(gate);
        }
        gate.Release();
        return null;
    }

    internal void RequireValid(Ticket ticket)
    {
        lock (_sync)
            if (ticket.Generation != _generation) throw new OperationCanceledException("Parameter request was canceled.");
    }

    private sealed class Permit(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
