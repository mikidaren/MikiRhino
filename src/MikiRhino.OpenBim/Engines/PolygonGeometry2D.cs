using MikiRhino.OpenBim.Models;

namespace MikiRhino.OpenBim.Engines;

public static class PolygonGeometry2D
{
    public const double Epsilon = 1e-8;
    public static double Cross(Point2 a, Point2 b) => a.X * b.Y - a.Y * b.X;
    public static double Dot(Point2 a, Point2 b) => a.X * b.X + a.Y * b.Y;
    public static IEnumerable<(Point2 A, Point2 B)> Edges(Point2[] p) =>
        p.Select((a, i) => (a, p[(i + 1) % p.Length]));
    public static double Area(Point2[] p) => Math.Abs(Edges(p).Sum(e => Cross(e.A - p[0], e.B - p[0]))) / 2;
    public static double MinDistance(Point2 p, Point2 a, Point2 b)
    {
        var axis = b - a;
        var length2 = Dot(axis, axis);
        return p.Distance(length2 == 0 ? a : a + axis * Math.Clamp(Dot(p - a, axis) / length2, 0, 1));
    }
    public static bool PointInPolygon(Point2 point, Point2[] polygon, double tolerance = Epsilon)
    {
        var inside = false;
        foreach (var (a, b) in Edges(polygon))
        {
            if (MinDistance(point, a, b) <= tolerance) return true;
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
        }
        return inside;
    }
    private static Point2? Crossing(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        var denominator = Cross(b - a, d - c);
        if (denominator == 0) return null;
        var t = Cross(c - a, d - c) / denominator;
        var u = Cross(c - a, b - a) / denominator;
        return t >= 0 && t <= 1 && u >= 0 && u <= 1 ? a + (b - a) * t : null;
    }
    public static bool SegmentsIntersect(Point2 a, Point2 b, Point2 c, Point2 d) =>
        Crossing(a, b, c, d) != null || new[] { MinDistance(a, c, d), MinDistance(b, c, d), MinDistance(c, a, b), MinDistance(d, a, b) }.Min() <= Epsilon;

    // Between vertex and edge-crossing elevations each interval endpoint is linear.
    // Midpoint quadrature integrates the intersection length exactly in that strip.
    public static double OverlapArea(Point2[] first, Point2[] second)
    {
        var elevations = first.Concat(second).Select(p => p.Y).ToHashSet();
        foreach (var a in Edges(first))
            foreach (var b in Edges(second))
                if (Crossing(a.A, a.B, b.A, b.B) is Point2 p) elevations.Add(p.Y);
        var ys = elevations.Order().ToArray();
        double area = 0;
        for (var k = 1; k < ys.Length; k++)
        {
            var height = ys[k] - ys[k - 1];
            var y = ys[k - 1] + height / 2;
            var a = Intercepts(first, y);
            var b = Intercepts(second, y);
            for (int i = 0, j = 0; i + 1 < a.Length && j + 1 < b.Length;)
            {
                area += height * Math.Max(0, Math.Min(a[i + 1], b[j + 1]) - Math.Max(a[i], b[j]));
                if (a[i + 1] < b[j + 1]) i += 2;
                else j += 2;
            }
        }
        return area;
    }
    private static double[] Intercepts(Point2[] p, double y) => Edges(p)
        .Where(e => (e.A.Y > y) != (e.B.Y > y))
        .Select(e => e.A.X + (y - e.A.Y) * (e.B.X - e.A.X) / (e.B.Y - e.A.Y)).Order().ToArray();

    public static bool IsSimple(Point2[]? polygon)
    {
        if (polygon is not { Length: >= 3 } || !polygon.All(Finite) || Area(polygon) <= Epsilon * Epsilon) return false;
        var edges = Edges(polygon).ToArray();
        for (var i = 0; i < edges.Length; i++)
        {
            var (a, b) = edges[i];
            if (a.Distance(b) <= Epsilon) return false;
            var c = edges[(i + 1) % edges.Length].B;
            if (MinDistance(c, a, b) <= Epsilon || MinDistance(a, b, c) <= Epsilon) return false;
            for (var j = i + 2; j < edges.Length; j++)
                if (!(i == 0 && j == edges.Length - 1) && SegmentsIntersect(a, b, edges[j].A, edges[j].B)) return false;
        }
        return true;
    }
    public static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
}
