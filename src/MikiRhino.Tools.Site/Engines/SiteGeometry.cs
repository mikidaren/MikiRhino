using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

internal static class SiteGeometry
{
    internal const double Epsilon = 1e-7;
    internal static double Cross(SitePoint2D a, SitePoint2D b) => a.X * b.Y - a.Y * b.X;
    internal static SitePoint2D Sub(SitePoint2D a, SitePoint2D b) => new(a.X - b.X, a.Y - b.Y);
    internal static SitePoint2D Add(SitePoint2D a, SitePoint2D b, double scale) => new(a.X + b.X * scale, a.Y + b.Y * scale);
    internal static bool Same(SitePoint2D a, SitePoint2D b) => Math.Abs(a.X - b.X) <= Epsilon && Math.Abs(a.Y - b.Y) <= Epsilon;
    internal static double SignedArea(IReadOnlyList<SitePoint2D> ring) => Edges(ring).Sum(edge => Cross(Sub(edge.A, ring[0]), Sub(edge.B, ring[0]))) / 2;
    internal static IEnumerable<(SitePoint2D A, SitePoint2D B)> Edges(IReadOnlyList<SitePoint2D> ring) => Enumerable.Range(0, ring.Count - 1).Select(i => (ring[i], ring[i + 1]));

    internal static SitePoint2D[] Ring(IReadOnlyList<SitePoint2D> points, bool requireClosed = true)
    {
        if (points.Count < 3 || points.Count > 2049 || points.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
            throw SiteI18n.Error("site.invalidPolygon");
        var closed = Same(points[0], points[^1]);
        if (requireClosed && !closed) throw SiteI18n.Error("site.invalidPolygon");
        var ring = closed ? points.ToArray() : [.. points, points[0]];
        ring[^1] = ring[0];
        if (ring.Length < 4 || Math.Abs(SignedArea(ring)) < Epsilon) throw SiteI18n.Error("site.invalidPolygon");
        var edges = Edges(ring).ToArray();
        for (var i = 0; i < edges.Length; i++)
        {
            if (Same(edges[i].A, edges[i].B)) throw SiteI18n.Error("site.invalidPolygon");
            var previous = ring[(i + edges.Length - 1) % edges.Length];
            if (OnSegment(ring[i + 1], previous, ring[i]) || OnSegment(previous, ring[i], ring[i + 1]))
                throw SiteI18n.Error("site.invalidPolygon");
            for (var j = i + 2; j < edges.Length; j++)
                if (!(i == 0 && j == edges.Length - 1) && Intersects(edges[i], edges[j])) throw SiteI18n.Error("site.invalidPolygon");
        }
        return ring;
    }

    internal static void ValidateHoles(SitePolygon polygon)
    {
        for (var i = 0; i < polygon.HolesM.Count; i++)
        {
            var hole = polygon.HolesM[i];
            if (!Contains(polygon.OuterRingM, hole[0]) || Edges(polygon.OuterRingM).Any(a => Edges(hole).Any(b => Intersects(a, b))))
                throw SiteI18n.Error("site.invalidPolygon");
            for (var j = 0; j < i; j++)
                if (Contains(polygon.HolesM[j], hole[0]) || Contains(hole, polygon.HolesM[j][0]) ||
                    Edges(polygon.HolesM[j]).Any(a => Edges(hole).Any(b => Intersects(a, b)))) throw SiteI18n.Error("site.invalidPolygon");
        }
    }

    internal static void ValidateOuterParts(IReadOnlyList<SitePoint2D[]> rings)
    {
        for (var i = 0; i < rings.Count; i++)
            for (var j = 0; j < i; j++)
                if (Contains(rings[i], rings[j][0]) || Contains(rings[j], rings[i][0]) ||
                    Edges(rings[i]).Any(a => Edges(rings[j]).Any(b => Intersects(a, b))))
                    throw SiteI18n.Error("site.invalidPolygon");
    }

    internal static bool Contains(IReadOnlyList<SitePoint2D> ring, SitePoint2D point)
    {
        var inside = false;
        foreach (var (a, b) in Edges(ring))
        {
            if (OnSegment(point, a, b)) return true;
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
        }
        return inside;
    }

    private static bool OnSegment(SitePoint2D point, SitePoint2D a, SitePoint2D b) =>
        Math.Abs(Cross(Sub(point, a), Sub(b, a))) <= Epsilon * Math.Max(1, Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2))) &&
        point.X >= Math.Min(a.X, b.X) - Epsilon && point.X <= Math.Max(a.X, b.X) + Epsilon &&
        point.Y >= Math.Min(a.Y, b.Y) - Epsilon && point.Y <= Math.Max(a.Y, b.Y) + Epsilon;

    private static bool Intersects((SitePoint2D A, SitePoint2D B) a, (SitePoint2D A, SitePoint2D B) b) =>
        Crossing(a, b) != null || OnSegment(a.A, b.A, b.B) || OnSegment(a.B, b.A, b.B) || OnSegment(b.A, a.A, a.B) || OnSegment(b.B, a.A, a.B);

    internal static SitePoint2D? Crossing((SitePoint2D A, SitePoint2D B) a, (SitePoint2D A, SitePoint2D B) b)
    {
        var axis = Sub(a.B, a.A);
        var other = Sub(b.B, b.A);
        var denominator = Cross(axis, other);
        if (Math.Abs(denominator) < 1e-14) return null;
        var t = Cross(Sub(b.A, a.A), other) / denominator;
        var u = Cross(Sub(b.A, a.A), axis) / denominator;
        return t >= 0 && t <= 1 && u >= 0 && u <= 1 ? Add(a.A, axis, t) : null;
    }

    // Even-odd scanline intervals preserve holes. Split strips at every vertex and edge crossing;
    // endpoints are linear within each strip, so midpoint integration is exact for polygonal input.
    internal static (double Union, double[] Individual) ClippedAreas(IReadOnlyList<SitePolygon> polygons, IReadOnlyList<SitePoint2D> boundary)
    {
        var rings = polygons.Select(p => new[] { p.OuterRingM }.Concat(p.HolesM).ToArray()).ToArray();
        var edges = rings.SelectMany(r => r).Append(boundary).SelectMany(Edges).ToArray();
        if (edges.Length > 4096) throw SiteI18n.Error("site.tooLarge");
        var elevations = edges.SelectMany(edge => new[] { edge.A.Y, edge.B.Y }).ToHashSet();
        for (var i = 0; i < edges.Length; i++)
            for (var j = i + 1; j < edges.Length; j++)
                if (Crossing(edges[i], edges[j]) is { } crossing)
                {
                    elevations.Add(crossing.Y);
                    if (elevations.Count > 20000) throw SiteI18n.Error("site.tooLarge");
                }
        var ys = elevations.Order().ToArray();
        var areas = new double[polygons.Count];
        double union = 0;
        for (var strip = 1; strip < ys.Length; strip++)
        {
            var height = ys[strip] - ys[strip - 1];
            var y = ys[strip - 1] + height / 2;
            var clip = Intervals([boundary], y);
            var all = new List<(double A, double B)>();
            for (var i = 0; i < rings.Length; i++)
                foreach (var a in Intervals(rings[i], y))
                    foreach (var b in clip)
                    {
                        var start = Math.Max(a.A, b.A);
                        var end = Math.Min(a.B, b.B);
                        if (end <= start) continue;
                        areas[i] += height * (end - start);
                        all.Add((start, end));
                    }
            double last = double.NegativeInfinity;
            foreach (var interval in all.OrderBy(interval => interval.A))
            {
                union += height * Math.Max(0, interval.B - Math.Max(last, interval.A));
                last = Math.Max(last, interval.B);
            }
        }
        return (union, areas);
    }

    private static (double A, double B)[] Intervals(IEnumerable<IReadOnlyList<SitePoint2D>> rings, double y)
    {
        var xs = rings.SelectMany(Edges).Where(edge => (edge.A.Y > y) != (edge.B.Y > y))
            .Select(edge => edge.A.X + (y - edge.A.Y) * (edge.B.X - edge.A.X) / (edge.B.Y - edge.A.Y)).Order().ToArray();
        return Enumerable.Range(0, xs.Length / 2).Select(i => (xs[i * 2], xs[i * 2 + 1])).ToArray();
    }
}
