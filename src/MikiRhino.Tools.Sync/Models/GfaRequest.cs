namespace MikiRhino.Tools.Sync.Models;

public sealed record GfaRequest(string DocumentUnits, IReadOnlyList<MetricSurface> Surfaces,
    double LevelBandHeightM = 3, double OriginElevationM = 0, string Locale = "en");
