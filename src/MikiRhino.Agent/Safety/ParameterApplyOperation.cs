namespace MikiRhino.Agent.Safety;

/// <summary>Commit consent is non-bypassable; the caller revalidates its capability after every approval wait.</summary>
public static class ParameterApplyOperation
{
    public static async Task<(bool Approved, T? Result)> RunAsync<T>(bool commit, ISafetyGate gate,
        string title, string description, Func<CancellationToken, Task> validate,
        Func<CancellationToken, Task<T>> execute, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentNullException.ThrowIfNull(execute);
        cancellationToken.ThrowIfCancellationRequested();
        await validate(cancellationToken).ConfigureAwait(false);
        if (commit && !await gate.RequestApprovalAsync(new(Guid.NewGuid().ToString("N"), ApprovalKind.DestructiveChange,
            title, description), cancellationToken).ConfigureAwait(false)) return (false, default);
        cancellationToken.ThrowIfCancellationRequested();
        await validate(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return (true, await execute(cancellationToken).ConfigureAwait(false));
    }
}
