namespace MikiRhino.Tools.Sync.Models;

public sealed record LevelArea(long Level, double BandStartM, double AreaM2, IReadOnlyList<Guid> ObjectIds);
public sealed record GfaReport(IReadOnlyList<LevelArea> PerLevelAreas, double? TotalGfaM2,
    IReadOnlyList<MetricWarning> Warnings, IReadOnlyList<MetricSurface> Evidence, bool IsComplete = true);
