namespace MikiRhino.Tools.Sync.Models;

public sealed record GeometryIssue(Guid ObjectId, bool IsValid, int NakedEdgeCount);
public sealed record DuplicateBlockGroup(string GeometrySignature, IReadOnlyList<Guid> DefinitionIds);
public sealed record NamingViolation(string EntityKind, Guid EntityId, string Name);
public sealed record SceneAuditReport(IReadOnlyList<Guid> EmptyLayers, IReadOnlyList<GeometryIssue> InvalidObjects,
    IReadOnlyList<Guid> UnnamedObjects, IReadOnlyList<Guid> MicroObjects,
    IReadOnlyList<DuplicateBlockGroup> DuplicateBlockGroups, IReadOnlyList<NamingViolation> NamingViolations);
