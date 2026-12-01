namespace MikiRhino.Tools.Sync.Models;

/// <param name="WallAreaIncludesGlazing">True: wall samples are gross facade areas; false: add glazing to opaque wall areas.</param>
public sealed record WwrRequest(string DocumentUnits, IReadOnlyList<MetricSurface> Surfaces,
    double MaxWwrThreshold = 0.45, bool WallAreaIncludesGlazing = true, string Locale = "en");
