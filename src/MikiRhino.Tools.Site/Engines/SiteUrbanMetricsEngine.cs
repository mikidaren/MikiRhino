using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

public static class SiteUrbanMetricsEngine
{
    public static SiteUrbanMetricsReport Analyze(IReadOnlyList<SiteBuilding> buildings, IReadOnlyList<SitePoint2D> sitePolygonM,
        double frontSetbackM = 0, double sideSetbackM = 0, double rearSetbackM = 0)
    {
        var boundary = SiteGeometry.Ring(sitePolygonM, false);
        if (new[] { frontSetbackM, sideSetbackM, rearSetbackM }.Any(value => !double.IsFinite(value) || value < 0))
            throw SiteI18n.Error("site.invalidSetback");
        var polygons = buildings.Select(building =>
        {
            if (!double.IsFinite(building.HeightM) || building.HeightM <= 0 || building.Levels is { } levels && (!double.IsFinite(levels) || levels <= 0))
                throw SiteI18n.Error("site.invalidData");
            var polygon = new SitePolygon(SiteGeometry.Ring(building.FootprintM, false))
            { HolesM = building.HolesM.Select(hole => (IReadOnlyList<SitePoint2D>)SiteGeometry.Ring(hole, false)).ToArray() };
            SiteGeometry.ValidateHoles(polygon);
            return polygon;
        }).ToArray();
        var siteArea = Math.Abs(SiteGeometry.SignedArea(boundary));
        var areas = SiteGeometry.ClippedAreas(polygons, boundary);
        var heights = buildings.Where((_, i) => areas.Individual[i] > SiteGeometry.Epsilon).Select(building => building.HeightM).Order().ToArray();
        var floorArea = buildings.Select((building, i) => areas.Individual[i] * (building.Levels ?? building.HeightM / 3.2)).Sum();
        var envelope = frontSetbackM == 0 && sideSetbackM == 0 && rearSetbackM == 0 ? boundary :
            Setback(boundary, frontSetbackM, sideSetbackM, rearSetbackM);
        return new(heights.Length, siteArea, Math.Clamp(areas.Union / siteArea, 0, 1), floorArea / siteArea,
            Quantile(heights, 0), Quantile(heights, .5), Quantile(heights, .9), Quantile(heights, 1), envelope,
            envelope.Count < 4 ? 0 : Math.Abs(SiteGeometry.SignedArea(envelope)));
    }

    /// <summary>Linear interpolation at (n-1)*p (Hyndman-Fan type 7). Empty samples report zero.</summary>
    private static double Quantile(double[] sorted, double probability)
    {
        if (sorted.Length == 0) return 0;
        var position = (sorted.Length - 1) * probability;
        var index = (int)Math.Floor(position);
        return sorted[index] + (sorted[Math.Min(index + 1, sorted.Length - 1)] - sorted[index]) * (position - index);
    }

    /// <summary>
    /// Convex half-plane offset. Classify an edge by its outward unit normal's dominant axis:
    /// south (negative Y) is front, north is rear, east/west and exact diagonal ties are sides.
    /// The result is independent of ring winding. A collapsed envelope returns an empty ring.
    /// </summary>
    public static IReadOnlyList<SitePoint2D> Setback(IReadOnlyList<SitePoint2D> sitePolygonM, double frontSetbackM, double sideSetbackM, double rearSetbackM)
    {
        if (new[] { frontSetbackM, sideSetbackM, rearSetbackM }.Any(value => !double.IsFinite(value) || value < 0))
            throw SiteI18n.Error("site.invalidSetback");
        var ring = SiteGeometry.Ring(sitePolygonM, false);
        if (SiteGeometry.SignedArea(ring) < 0) Array.Reverse(ring);
        for (var i = 0; i < ring.Length - 1; i++)
            if (SiteGeometry.Cross(SiteGeometry.Sub(ring[i + 1], ring[i]), SiteGeometry.Sub(ring[(i + 2) % (ring.Length - 1)], ring[i + 1])) < -SiteGeometry.Epsilon)
                throw SiteI18n.Error("site.invalidSetback");
        var result = ring.Take(ring.Length - 1).ToList();
        foreach (var (a, b) in SiteGeometry.Edges(ring))
        {
            var edge = SiteGeometry.Sub(b, a);
            var length = Math.Sqrt(edge.X * edge.X + edge.Y * edge.Y);
            var normal = new SitePoint2D(edge.Y / length, -edge.X / length);
            var setback = Math.Abs(normal.Y) > Math.Abs(normal.X) + 1e-12 ? normal.Y < 0 ? frontSetbackM : rearSetbackM : sideSetbackM;
            double Distance(SitePoint2D point) => SiteGeometry.Cross(edge, SiteGeometry.Sub(point, a)) / length - setback;
            var clipped = new List<SitePoint2D>();
            for (var i = 0; i < result.Count; i++)
            {
                var start = result[i];
                var end = result[(i + 1) % result.Count];
                var d1 = Distance(start);
                var d2 = Distance(end);
                if (d1 >= 0) clipped.Add(start);
                if ((d1 >= 0) != (d2 >= 0)) clipped.Add(SiteGeometry.Add(start, SiteGeometry.Sub(end, start), d1 / (d1 - d2)));
            }
            result = clipped;
            if (result.Count < 3) return [];
        }
        var output = result.Where((point, i) => !SiteGeometry.Same(point, result[(i + 1) % result.Count])).ToList();
        if (output.Count < 3) return [];
        output.Add(output[0]);
        return Math.Abs(SiteGeometry.SignedArea(output)) <= SiteGeometry.Epsilon ? [] : output;
    }
}
