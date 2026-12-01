namespace MikiRhino.Agent.Safety;

public enum ApprovalKind { ToolWrite, DesignBasis, DestructiveChange, EndpointSwitch }

public sealed record ApprovalRequest(string ApprovalId, ApprovalKind Kind, string Title, string Description)
{
    public bool NonBypassable => Kind != ApprovalKind.ToolWrite;
}
