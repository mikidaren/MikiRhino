using System.Globalization;
using MikiRhino.Tools.Toolkit.Localization;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Engines;

public static class ExplodedAxonEngine
{
    public static IReadOnlyList<ExplosionMove> Explode(IReadOnlyList<ExplosionPart> parts, ExplosionRequest request, string locale = "en")
    {
        if (parts.Count is < 1 or > 4000 || parts.Any(p => !p.CenterM.IsFinite || string.IsNullOrWhiteSpace(p.Id)) ||
            parts.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != parts.Count ||
            !double.IsFinite(request.DistanceM) || request.DistanceM <= 0 || !double.IsFinite(request.LevelToleranceM) || request.LevelToleranceM <= 0 ||
            !Enum.IsDefined(request.GroupBy) || !Enum.IsDefined(request.Direction)) throw ToolkitI18n.Error("toolkit.invalid", locale);
        var ordered = parts.OrderBy(p => p.CenterM.Z).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
        var groups = new List<(string Key, List<ExplosionPart> Parts)>();
        if (request.GroupBy == ExplosionGrouping.LevelZ)
        {
            // Stable bounded buckets: no single-link chaining across elevations farther than the requested tolerance.
            foreach (var part in ordered)
            {
                if (groups.Count == 0 || part.CenterM.Z - groups[^1].Parts[0].CenterM.Z > request.LevelToleranceM)
                    groups.Add((part.CenterM.Z.ToString("G17", CultureInfo.InvariantCulture), []));
                groups[^1].Parts.Add(part);
            }
        }
        else groups.AddRange(parts.GroupBy(p => request.GroupBy == ExplosionGrouping.Layer ? p.Layer : p.Category, StringComparer.Ordinal)
            .OrderBy(g => g.Average(p => p.CenterM.Z)).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.OrderBy(p => p.Id, StringComparer.Ordinal).ToList())));
        var moves = new List<ExplosionMove>();
        for (var i = 0; i < groups.Count; i++)
        {
            var distance = request.DistanceM * i;
            var vector = request.Direction == ExplosionDirection.VerticalZ ? new PointM(0, 0, distance)
                : new PointM(distance, distance, distance);
            foreach (var part in groups[i].Parts) moves.Add(new(part.Id, groups[i].Key, vector, new(part.CenterM, part.CenterM + vector)));
        }
        return moves;
    }

    public static AxonCamera Camera(AxonPreset preset, AxonQuadrant quadrant, PointM targetM, double distanceM, string locale = "en")
    {
        if (!Enum.IsDefined(preset) || !Enum.IsDefined(quadrant) || !targetM.IsFinite || !double.IsFinite(distanceM) || distanceM <= 0)
            throw ToolkitI18n.Error("toolkit.invalid", locale);
        var sx = quadrant is AxonQuadrant.Northeast or AxonQuadrant.Southeast ? 1 : -1;
        var sy = quadrant is AxonQuadrant.Northeast or AxonQuadrant.Northwest ? 1 : -1;
        var elevation = preset switch { AxonPreset.Isometric => Math.Asin(1 / Math.Sqrt(3)), AxonPreset.Military => Math.PI / 4, _ => Math.Atan(.5) };
        var horizontal = Math.Cos(elevation) / Math.Sqrt(2); var direction = new PointM(sx * horizontal, sy * horizontal, Math.Sin(elevation));
        var up = (new PointM(0, 0, 1) - direction * direction.Z).Unit;
        return new(targetM + direction * distanceM, targetM, up, preset == AxonPreset.Military ? new(1, Math.Sqrt(2), 1) : new(1, 1, 1));
    }
}
