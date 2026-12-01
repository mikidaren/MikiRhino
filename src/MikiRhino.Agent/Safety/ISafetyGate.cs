namespace MikiRhino.Agent.Safety;

public interface ISafetyGate
{
    Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken = default);
}
