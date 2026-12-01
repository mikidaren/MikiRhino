using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

public static class SectionPochePlanner
{
    public static IReadOnlyList<SectionPochePlan> Plan(IReadOnlyList<IReadOnlyList<Point2D>> loops, string patternName = "Solid",
        double patternScale = 1, double tolerance = 1e-8) =>
        Plan(loops, new int[Math.Min(loops.Count, 256)], patternName, patternScale, tolerance);

    // A Brep toggles only its own material. Keep boundaries where the UNION changes between empty and occupied.
    public static IReadOnlyList<SectionPochePlan> Plan(IReadOnlyList<IReadOnlyList<Point2D>> loops,
        IReadOnlyList<int> solidIds, string patternName = "Solid", double patternScale = 1, double tolerance = 1e-8)
    {
        if (solidIds.Count != loops.Count || loops.Count is < 1 or > 256 || loops.Sum(loop => (long)loop.Count) > 4096 ||
            patternName is not ("Solid" or "ANSI31" or "DiagonalCross") || !double.IsFinite(patternScale) || patternScale <= 0 ||
            !double.IsFinite(tolerance) || tolerance <= 0) throw Invalid();
        var rings = loops.Select(loop => (IReadOnlyList<Point2D>)Array.AsReadOnly(loop.ToArray())).ToArray();
        var areas = new double[rings.Length];
        for (var i = 0; i < rings.Length; i++)
        {
            var ring = rings[i];
            if (ring.Count < 4 || ring[0] != ring[^1] || ring.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1e12 || Math.Abs(p.Y) > 1e12)) throw Invalid();
            for (var j = 0; j < ring.Count - 1; j++)
            {
                var a = ring[j];
                var b = ring[j + 1];
                var length = Distance(a, b);
                if (!double.IsFinite(length) || length <= tolerance) throw Invalid();
                areas[i] += Cross(ring[0], a, b);
                var c = ring[(j + 2) % (ring.Count - 1)];
                if (NearSegment(a, b, c, tolerance) || NearSegment(c, a, b, tolerance)) throw Invalid(); // adjacent backtracking
                for (var k = j + 2; k < ring.Count - 1; k++)
                    if (!(j == 0 && k == ring.Count - 2) && Intersects(a, b, ring[k], ring[k + 1], tolerance)) throw Invalid();
                for (var earlier = 0; earlier < i; earlier++)
                    for (var k = 0; k < rings[earlier].Count - 1; k++)
                        if (Intersects(a, b, rings[earlier][k], rings[earlier][k + 1], tolerance)) throw Invalid();
            }
            areas[i] = Math.Abs(areas[i]) / 2;
            if (!double.IsFinite(areas[i]) || areas[i] <= tolerance * tolerance) throw Invalid();
        }
        var parents = new int[rings.Length];
        for (var i = 0; i < rings.Length; i++)
            parents[i] = Enumerable.Range(0, rings.Length).Where(j => areas[j] > areas[i] && Contains(rings[j], rings[i][0]))
                .OrderBy(j => areas[j]).FirstOrDefault(-1);
        var holes = new Dictionary<int, List<IReadOnlyList<Point2D>>>();
        var active = new HashSet<int>();
        void Toggle(int id) { if (!active.Remove(id)) active.Add(id); }
        void Visit(int i, int outer)
        {
            var wasEmpty = active.Count == 0;
            Toggle(solidIds[i]);
            if (wasEmpty)
            {
                outer = i;
                holes.Add(i, []);
            }
            else if (active.Count == 0) holes[outer].Add(rings[i]);
            for (var j = 0; j < rings.Length; j++) if (parents[j] == i) Visit(j, outer);
            Toggle(solidIds[i]);
        }
        for (var i = 0; i < rings.Length; i++) if (parents[i] < 0) Visit(i, -1);
        return holes.Select(group => new SectionPochePlan(rings[group.Key], group.Value, patternName, patternScale)).ToArray();
    }

    private static double Cross(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    private static double Distance(Point2D a, Point2D b) => double.Hypot(a.X - b.X, a.Y - b.Y);
    private static bool NearSegment(Point2D p, Point2D a, Point2D b, double tolerance)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        return Distance(p, new(a.X + t * dx, a.Y + t * dy)) <= tolerance;
    }

    private static bool Intersects(Point2D a, Point2D b, Point2D c, Point2D d, double tolerance)
    {
        if (Math.Max(a.X, b.X) + tolerance < Math.Min(c.X, d.X) || Math.Max(c.X, d.X) + tolerance < Math.Min(a.X, b.X) ||
            Math.Max(a.Y, b.Y) + tolerance < Math.Min(c.Y, d.Y) || Math.Max(c.Y, d.Y) + tolerance < Math.Min(a.Y, b.Y)) return false;
        return NearSegment(a, c, d, tolerance) || NearSegment(b, c, d, tolerance) ||
            NearSegment(c, a, b, tolerance) || NearSegment(d, a, b, tolerance) ||
            Math.Sign(Cross(a, b, c)) != Math.Sign(Cross(a, b, d)) && Math.Sign(Cross(c, d, a)) != Math.Sign(Cross(c, d, b));
    }

    private static bool Contains(IReadOnlyList<Point2D> ring, Point2D point)
    {
        var inside = false;
        for (var i = 1; i < ring.Count; i++)
        {
            var a = ring[i - 1];
            var b = ring[i];
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
    private static InvalidOperationException Invalid() => DrawingI18n.Error("drawing.invalidLoops");
}
