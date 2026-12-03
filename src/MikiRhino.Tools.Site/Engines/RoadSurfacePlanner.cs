using System.Text.Json;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

public sealed record RoadSurfaceOptions(bool Enabled = true, double ElevationM = .02)
{
    public static RoadSurfaceOptions Read(JsonElement args)
    {
        var enabled = !args.TryGetProperty("createRoadSurfaces", out var flag) || flag.GetBoolean();
        var elevation = args.TryGetProperty("roadSurfaceElevationM", out var e) ? e.GetDouble() : .02;
        if (!double.IsFinite(elevation) || elevation is < -1 or > 2) throw SiteI18n.Error("site.invalidData");
        return new(enabled, elevation);
    }
}

public sealed record RoadSurfacePlan(double WidthM, double ElevationM,
    IReadOnlyList<IReadOnlyList<SitePoint2D>> Strips, IReadOnlyList<SitePoint2D> RoundJoins);

/// <summary>Construct exact-width segment strips and round join centres in local metric coordinates.</summary>
public static class RoadSurfacePlanner
{
    public static RoadSurfacePlan Plan(SiteRoad road, double elevationM = .02)
    {
        if (!double.IsFinite(road.WidthM) || road.WidthM <= 0 || !double.IsFinite(elevationM) ||
            elevationM is < -1 or > 2 || road.CenterlineM.Count < 2) throw SiteI18n.Error("site.invalidData");
        var cap = road.RoadClass switch
        {
            "footway" or "path" or "steps" => 2.2,
            "cycleway" or "bridleway" => 5d,
            "pedestrian" => 12d,
            _ => 100d
        };
        var width = Math.Min(road.WidthM, cap);
        var radius = width / 2;
        var strips = new List<IReadOnlyList<SitePoint2D>>();
        for (var i = 1; i < road.CenterlineM.Count; i++)
        {
            var a = road.CenterlineM[i - 1]; var b = road.CenterlineM[i];
            var dx = b.X - a.X; var dy = b.Y - a.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (!double.IsFinite(length) || length <= SiteGeometry.Epsilon) throw SiteI18n.Error("site.invalidData");
            var nx = -dy * radius / length; var ny = dx * radius / length;
            var first = new SitePoint2D(a.X + nx, a.Y + ny);
            strips.Add([first, new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), new(a.X - nx, a.Y - ny), first]);
        }
        var joins = road.CenterlineM.Skip(1).SkipLast(1).ToList();
        if (road.CenterlineM.Count > 2 && SiteGeometry.Same(road.CenterlineM[0], road.CenterlineM[^1]))
            joins.Add(road.CenterlineM[0]);
        return new(width, elevationM, strips, joins.Distinct().ToArray());
    }
}
