using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Options.Models;

namespace MikiRhino.Tools.Options.Engines;

/// <summary>Record a transition only after a successful native receipt. Commit receipts survive late cancellation.</summary>
public static class DesignOptionOperation
{
    public static ToolCallResult Execute(DesignOptionStore store, string setId, string optionId, DesignOptionBinding binding,
        bool commit, Func<DesignOption, ToolCallResult> native, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var option = store.Require(setId, optionId, binding, commit);
        var result = native(option);
        if (!result.Success) return result;
        if (commit) store.Commit(setId, optionId, binding);
        else { token.ThrowIfCancellationRequested(); store.Preview(setId, optionId, binding); }
        return result;
    }
}
