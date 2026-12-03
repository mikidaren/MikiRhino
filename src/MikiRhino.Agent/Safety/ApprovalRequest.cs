namespace MikiRhino.Agent.Safety;

public enum ApprovalKind { ToolWrite, DesignBasis, DestructiveChange, EndpointSwitch }

public sealed record ApprovalRequest(string ApprovalId, ApprovalKind Kind, string Title, string Description)
{
    // External side effects outside the CAD Undo boundary may still demand explicit consent.
    public bool RequiresExplicitApproval { get; init; }
    public bool NonBypassable => Kind == ApprovalKind.EndpointSwitch || RequiresExplicitApproval;
}
