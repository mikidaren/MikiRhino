namespace MikiRhino.Tools.Sync.Models;

public sealed record OrientationRatio(string Orientation, double? WallAreaM2, double? GlazingAreaM2,
    double? GrossWallAreaM2, double? Wwr, IReadOnlyList<Guid> ObjectIds);
public sealed record WwrReport(IReadOnlyList<OrientationRatio> OrientationBreakdown, double? OverallWwr,
    IReadOnlyList<Guid> ViolatingObjectIds, IReadOnlyList<MetricWarning> Warnings,
    IReadOnlyList<MetricSurface> Evidence, bool WallAreaIncludesGlazing, bool IsComplete = true);
