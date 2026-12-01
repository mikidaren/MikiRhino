namespace MikiRhino.Tools.Sync.Models;

public sealed record LayerRename(Guid LayerId, string OriginalName, string NewName);
public sealed record ObjectRename(Guid ObjectId, string OriginalName, string NewName);
public sealed record BlockConsolidation(Guid SourceDefinitionId, Guid TargetDefinitionId);
public sealed record CleanupPlan(string RulePreset, string SceneHash, string PlanHash,
    IReadOnlyList<LayerRename> LayerRenames, IReadOnlyList<Guid> LayerDeletes,
    IReadOnlyList<ObjectRename> ObjectRenames, IReadOnlyList<BlockConsolidation> BlockConsolidations);
