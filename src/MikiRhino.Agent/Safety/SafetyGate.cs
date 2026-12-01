using MikiRhino.Agent.Localization;

namespace MikiRhino.Agent.Safety;

public sealed class SafetyGate : ISafetyGate
{
    private readonly Func<ApprovalRequest, CancellationToken, Task<bool>> _handler;
    private volatile ExecutionMode _mode;

    public SafetyGate(ExecutionMode mode, Func<ApprovalRequest, CancellationToken, Task<bool>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        Mode = mode;
    }

    public ExecutionMode Mode
    {
        get => _mode;
        set
        {
            if (!Enum.IsDefined(value)) throw AgentI18n.Error("safety.invalidMode");
            _mode = value;
        }
    }

    public async Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null || !Enum.IsDefined(request.Kind) || string.IsNullOrWhiteSpace(request.ApprovalId) ||
            string.IsNullOrWhiteSpace(request.Title) || request.Description is null)
            throw AgentI18n.Error("safety.invalidApproval");
        if (_mode == ExecutionMode.YoloAutoApprove && request.Kind == ApprovalKind.ToolWrite) return true;
        var approved = await _handler(request, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return approved;
    }
}
