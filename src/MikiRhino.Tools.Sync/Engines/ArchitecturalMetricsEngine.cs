using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Engines;

public static class ArchitecturalMetricsEngine
{
    private static readonly string[] Orientations = ["N", "E", "S", "W", "Roof"];

    public static GfaReport ComputeGfa(GfaRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.LevelBandHeightM) || request.LevelBandHeightM <= 0 || !double.IsFinite(request.OriginElevationM))
            throw new ArgumentOutOfRangeException(nameof(request), SyncMessages.Text("sync.invalidMetricRequest", request.Locale));
        var warnings = new List<MetricWarning>();
        var evidence = Evidence(request.Surfaces);
        var scale = MetresPerUnit(request.DocumentUnits);
        if (scale is null)
            return new([], null, [SyncMessages.Warning("sync.metrics.unsupportedUnits", request.Locale)], evidence, false);
        var measured = new List<(long Level, double Area, Guid Id)>();
        foreach (var surface in request.Surfaces.OrderBy(x => x.ObjectId).ThenBy(x => x.FaceIndex))
        {
            var area = Area(surface, scale.Value, warnings, request.Locale);
            if (area is null) continue;
            if (surface.ElevationDocumentUnits is not { } elevation || !double.IsFinite(elevation))
            { warnings.Add(SyncMessages.Warning("sync.metrics.missingElevation", request.Locale, surface.ObjectId)); continue; }
            var level = Math.Floor((elevation * scale.Value - request.OriginElevationM) / request.LevelBandHeightM);
            if (!double.IsFinite(level) || level <= long.MinValue || level >= long.MaxValue)
            { warnings.Add(SyncMessages.Warning("sync.metrics.overflow", request.Locale, surface.ObjectId)); continue; }
            measured.Add(((long)level, area.Value, surface.ObjectId));
        }
        var levels = new List<LevelArea>();
        foreach (var group in measured.GroupBy(x => x.Level).OrderBy(x => x.Key))
        {
            var area = group.Sum(x => x.Area);
            var elevation = request.OriginElevationM + group.Key * request.LevelBandHeightM;
            if (!double.IsFinite(area) || !double.IsFinite(elevation))
            { warnings.Add(SyncMessages.Warning("sync.metrics.overflow", request.Locale)); continue; }
            levels.Add(new(group.Key, elevation, area, group.Select(x => x.Id).Distinct().Order().ToArray()));
        }
        var sum = levels.Sum(x => x.AreaM2);
        if (!double.IsFinite(sum)) warnings.Add(SyncMessages.Warning("sync.metrics.overflow", request.Locale));
        if (levels.Count == 0) warnings.Add(SyncMessages.Warning("sync.metrics.noFloors", request.Locale));
        return new(levels, levels.Count > 0 && double.IsFinite(sum) && warnings.All(x => x.Code != "sync.metrics.overflow") ? sum : null,
            warnings, evidence, warnings.Count == 0);
    }

    public static WwrReport ComputeWwr(WwrRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.MaxWwrThreshold) || request.MaxWwrThreshold is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(request), SyncMessages.Text("sync.invalidMetricRequest", request.Locale));
        var warnings = new List<MetricWarning>();
        var measured = new List<(string Orientation, string Role, double Area, Guid Id)>();
        var scale = MetresPerUnit(request.DocumentUnits);
        if (scale is null) warnings.Add(SyncMessages.Warning("sync.metrics.unsupportedUnits", request.Locale));
        foreach (var surface in request.Surfaces.OrderBy(x => x.ObjectId).ThenBy(x => x.FaceIndex))
        {
            if (scale is null) continue;
            var area = Area(surface, scale.Value, warnings, request.Locale);
            if (area is null) continue;
            if (surface.RoleTag is not ("wall" or "glazing"))
            { warnings.Add(SyncMessages.Warning("sync.metrics.unknownRole", request.Locale, surface.ObjectId)); continue; }
            var orientation = Orientation(surface.Normal, surface.OrientationHint);
            if (orientation is null)
            { warnings.Add(SyncMessages.Warning("sync.metrics.orientationUnknown", request.Locale, surface.ObjectId)); continue; }
            measured.Add((orientation, surface.RoleTag, area.Value, surface.ObjectId));
        }
        var bins = new List<OrientationRatio>();
        var violations = new HashSet<Guid>();
        foreach (var orientation in Orientations)
        {
            var rows = measured.Where(x => x.Orientation == orientation).ToArray();
            var wall = rows.Where(x => x.Role == "wall").Sum(x => x.Area);
            var glazing = rows.Where(x => x.Role == "glazing").Sum(x => x.Area);
            var gross = request.WallAreaIncludesGlazing ? wall : wall + glazing;
            var hasWall = rows.Any(x => x.Role == "wall");
            double? ratio = hasWall && gross > 0 && double.IsFinite(wall) && double.IsFinite(gross) && double.IsFinite(glazing) ? glazing / gross : null;
            if (ratio is { } number && !double.IsFinite(number)) ratio = null;
            if (!double.IsFinite(wall) || !double.IsFinite(glazing) || !double.IsFinite(gross))
                warnings.Add(SyncMessages.Warning("sync.metrics.overflow", request.Locale));
            if ((!hasWall || gross == 0) && glazing > 0) warnings.Add(SyncMessages.Warning("sync.metrics.missingWall", request.Locale));
            if (ratio > 1) warnings.Add(SyncMessages.Warning("sync.metrics.glazingExceedsWall", request.Locale));
            var ids = rows.Select(x => x.Id).Distinct().Order().ToArray();
            if (ratio > request.MaxWwrThreshold) violations.UnionWith(ids);
            bins.Add(new(orientation, Finite(wall), Finite(glazing), Finite(gross), ratio, ids));
        }
        var totalWall = bins.Sum(x => x.GrossWallAreaM2 ?? 0);
        var totalGlazing = bins.Sum(x => x.GlazingAreaM2 ?? 0);
        if (!double.IsFinite(totalWall) || !double.IsFinite(totalGlazing))
            warnings.Add(SyncMessages.Warning("sync.metrics.overflow", request.Locale));
        var complete = warnings.All(x => x.Code is not ("sync.metrics.overflow" or "sync.metrics.missingWall" or "sync.metrics.unsupportedUnits"));
        var overall = complete && totalWall > 0 && double.IsFinite(totalWall) && double.IsFinite(totalGlazing) ? Finite(totalGlazing / totalWall) : null;
        return new(bins, overall, violations.Order().ToArray(), warnings, Evidence(request.Surfaces), request.WallAreaIncludesGlazing,
            warnings.Count == 0);
    }

    /// <summary>World +Y=N, +X=E. At a horizontal diagonal N/S wins ties; slopes of 45 degrees or more are Roof.</summary>
    public static string? Orientation(CadPoint? normal, string? hint = null)
    {
        if (!string.IsNullOrWhiteSpace(hint)) return Orientations.FirstOrDefault(x => string.Equals(x, hint.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normal is null || !double.IsFinite(normal.X) || !double.IsFinite(normal.Y) || !double.IsFinite(normal.Z)) return null;
        var max = Math.Max(Math.Abs(normal.X), Math.Max(Math.Abs(normal.Y), Math.Abs(normal.Z)));
        if (max == 0) return null;
        var x = normal.X / max; var y = normal.Y / max; var z = normal.Z / max;
        if (Math.Abs(z) >= Math.Sqrt(x * x + y * y)) return "Roof";
        return Math.Abs(y) >= Math.Abs(x) ? y >= 0 ? "N" : "S" : x >= 0 ? "E" : "W";
    }

    private static double? Area(MetricSurface surface, double scale, List<MetricWarning> warnings, string locale)
    {
        string? error = !surface.IsValid ? "sync.metrics.invalidGeometry" :
            surface.AreaM2.HasValue && surface.AreaDocumentUnitsSquared.HasValue ? "sync.metrics.ambiguousArea" : null;
        var area = surface.AreaM2 ?? surface.AreaDocumentUnitsSquared * scale * scale;
        error ??= area is null || !double.IsFinite(area.Value) || area < 0 ? "sync.metrics.invalidArea" : null;
        if (error is null) return area;
        warnings.Add(SyncMessages.Warning(error, locale, surface.ObjectId));
        return null;
    }

    private static double? MetresPerUnit(string units) => units.ToLowerInvariant() switch
    {
        "millimeters" or "millimetres" or "mm" => 0.001, "centimeters" or "centimetres" or "cm" => 0.01,
        "meters" or "metres" or "m" => 1, "feet" or "ft" => 0.3048, "inches" or "in" => 0.0254,
        "kilometers" or "kilometres" or "km" => 1000, "yards" or "yd" => 0.9144, "miles" => 1609.344,
        "microns" => 0.000001, "decimeters" => 0.1, "nanometers" => 1e-9, _ => null
    };

    private static double? Finite(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;
    private static MetricSurface[] Evidence(IReadOnlyList<MetricSurface> surfaces) => surfaces.OrderBy(x => x.ObjectId).ThenBy(x => x.FaceIndex)
        .Select(x => x with
        {
            AreaM2 = Finite(x.AreaM2), AreaDocumentUnitsSquared = Finite(x.AreaDocumentUnitsSquared),
            ElevationDocumentUnits = Finite(x.ElevationDocumentUnits),
            Normal = x.Normal is { } n && double.IsFinite(n.X) && double.IsFinite(n.Y) && double.IsFinite(n.Z) ? n : null
        }).ToArray();
}
