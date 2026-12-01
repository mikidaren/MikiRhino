using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

public interface ITransactionScope : IDisposable
{
    void Begin(string description);
    void Complete();
}

/// <summary>Shared lifecycle for real host adapters and deterministic tests. Backend callbacks own their undo record only.</summary>
public sealed class TransactionLifecycle(Action<string> begin, Action commit, Action rollback) : ITransactionScope
{
    private enum State { Created, Active, Completed, Disposed }
    private State _state;

    public void Begin(string description)
    {
        if (_state != State.Created || string.IsNullOrWhiteSpace(description)) throw HostI18n.Error("host.transaction.state");
        _state = State.Active;
        try { begin(description); }
        catch (Exception primary) { AbortAfterFailure(primary); throw; }
    }

    public void Complete()
    {
        if (_state != State.Active) throw HostI18n.Error("host.transaction.state");
        try { commit(); _state = State.Completed; }
        catch (Exception primary) { AbortAfterFailure(primary); throw; }
    }

    public void Dispose()
    {
        var previous = _state;
        _state = State.Disposed;
        if (previous == State.Active) rollback();
    }

    private void AbortAfterFailure(Exception primary)
    {
        _state = State.Disposed;
        try { rollback(); }
        catch (Exception cleanup)
        {
            var error = new AggregateException(HostI18n.Text("host.transaction.cleanup"), primary, cleanup);
            error.Data["i18nKey"] = "host.transaction.cleanup";
            throw error;
        }
    }
}
