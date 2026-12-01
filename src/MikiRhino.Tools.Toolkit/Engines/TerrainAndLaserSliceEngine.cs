using MikiRhino.Tools.Toolkit.Localization;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Engines;

public static class TerrainAndLaserSliceEngine
{
    private readonly record struct CircleTriangle(Triangle Triangle, double X, double Y, double RadiusSquared);
    public static TerrainMesh Triangulate(IReadOnlyList<PointM> input, string locale = "en", CancellationToken cancellationToken = default)
    {
        if (input.Count > 10000) throw ToolkitI18n.Error("toolkit.limit", locale);
        if (input.Count < 3 || input.Any(p => !p.IsFinite || Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z))) > 1e12)) throw ToolkitI18n.Error("toolkit.invalid", locale);
        var vertices = new List<PointM>();
        foreach (var group in input.GroupBy(p => (p.X, p.Y)).OrderBy(g => g.Key.X).ThenBy(g => g.Key.Y))
        {
            var elevations = group.Select(p => p.Z).Order().ToArray();
            if (elevations[^1] - elevations[0] > 1e-9) throw ToolkitI18n.Error("toolkit.degenerate", locale);
            vertices.Add(new(group.Key.X, group.Key.Y, elevations[0]));
        }
        if (vertices.Count < 3) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var minX = vertices.Min(p => p.X); var minY = vertices.Min(p => p.Y);
        var scale = Math.Max(vertices.Max(p => p.X) - minX, vertices.Max(p => p.Y) - minY);
        if (scale <= 1e-12) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var points = vertices.Select(p => new PointM((p.X - minX) / scale, (p.Y - minY) / scale)).ToList();
        var n = points.Count; points.AddRange([new(-32, -16), new(32, -16), new(0, 32)]);
        var active = new List<CircleTriangle> { Circumcircle(new(n, n + 1, n + 2), points) }; var finished = new List<Triangle>();
        for (var i = 0; i < n; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var p = points[i]; var edges = new Dictionary<(int A, int B), int>();
            void Edge(int a, int b) { var key = a < b ? (a, b) : (b, a); edges[key] = edges.GetValueOrDefault(key) + 1; }
            for (var j = active.Count - 1; j >= 0; j--)
            {
                var triangle = active[j]; var dx = p.X - triangle.X; var dy = p.Y - triangle.Y;
                if (dx * dx + dy * dy <= triangle.RadiusSquared + 1e-13 * Math.Max(1, triangle.RadiusSquared))
                {
                    var t = triangle.Triangle; Edge(t.A, t.B); Edge(t.B, t.C); Edge(t.C, t.A); active.RemoveAt(j);
                }
                else if (triangle.X + Math.Sqrt(triangle.RadiusSquared) < p.X - 1e-12)
                { finished.Add(triangle.Triangle); active.RemoveAt(j); }
            }
            foreach (var (edge, count) in edges.OrderBy(e => e.Key.A).ThenBy(e => e.Key.B)) if (count == 1)
            {
                var a = edge.A; var b = edge.B; var winding = PointM.Cross(points[b] - points[a], p - points[a]).Z;
                if (Math.Abs(winding) <= 1e-15) continue;
                if (winding < 0) (a, b) = (b, a);
                active.Add(Circumcircle(new(a, b, i), points));
            }
        }
        finished.AddRange(active.Select(t => t.Triangle));
        var triangles = finished.Where(t => t.A < n && t.B < n && t.C < n).Select(CanonicalTriangle)
            .Distinct().OrderBy(t => t.A).ThenBy(t => t.B).ThenBy(t => t.C).ToArray();
        if (triangles.Length == 0 || triangles.SelectMany(t => new[] { t.A, t.B, t.C }).Distinct().Count() != n) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var area = 0d; var slope = 0d;
        foreach (var t in triangles)
        {
            var normal = PointM.Cross(vertices[t.B] - vertices[t.A], vertices[t.C] - vertices[t.A]);
            if (normal.Z <= 0) throw ToolkitI18n.Error("toolkit.degenerate", locale);
            area += normal.Length / 2;
            slope = Math.Max(slope, Math.Atan2(Math.Sqrt(normal.X * normal.X + normal.Y * normal.Y), normal.Z) * 180 / Math.PI);
        }
        return new(vertices, triangles, area, slope, input.Count - n);
    }

    private static Triangle CanonicalTriangle(Triangle t) => t.A < t.B && t.A < t.C ? t : t.B < t.C ? new(t.B, t.C, t.A) : new(t.C, t.A, t.B);
    private static CircleTriangle Circumcircle(Triangle t, IReadOnlyList<PointM> points)
    {
        var a = points[t.A]; var b = points[t.B] - a; var c = points[t.C] - a;
        var d = 2 * PointM.Cross(b, c).Z; var bl = PointM.Dot(b, b); var cl = PointM.Dot(c, c);
        var x = (c.Y * bl - b.Y * cl) / d; var y = (b.X * cl - c.X * bl) / d;
        return new(t, a.X + x, a.Y + y, x * x + y * y);
    }

    public static LaserSliceResult Slice(TerrainMesh mesh, LaserSliceRequest request, string locale = "en", CancellationToken cancellationToken = default)
    {
        if (mesh.VerticesM.Count is < 3 or > 10000 || mesh.Triangles.Count is < 1 or > 25000 || mesh.VerticesM.Any(p => !p.IsFinite || Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z))) > 1e12) ||
            mesh.Triangles.Any(t => t.A < 0 || t.B < 0 || t.C < 0 || t.A >= mesh.VerticesM.Count || t.B >= mesh.VerticesM.Count || t.C >= mesh.VerticesM.Count) ||
            new[] { request.MinElevationM, request.MaxElevationM, request.ScaleDenominator, request.BoardThicknessMm, request.SheetWidthMm, request.SheetHeightMm, request.GapMm }.Any(v => !double.IsFinite(v)) ||
            request.MinElevationM > request.MaxElevationM || request.ScaleDenominator <= 0 || request.ScaleDenominator > 1e6 || request.BoardThicknessMm is < 1 or > 10 ||
            request.SheetWidthMm <= 0 || request.SheetHeightMm <= 0 || request.GapMm < 0) throw ToolkitI18n.Error("toolkit.invalid", locale);
        // A laser stack is a 2.5D height field. Reject folds/vertical facets, which need a solid slicer.
        foreach (var triangle in mesh.Triangles)
            if (PointM.Cross(mesh.VerticesM[triangle.B] - mesh.VerticesM[triangle.A], mesh.VerticesM[triangle.C] - mesh.VerticesM[triangle.A]).Z <= 0)
                throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var step = request.BoardThicknessMm * request.ScaleDenominator / 1000;
        var count = Math.Floor((request.MaxElevationM - request.MinElevationM) / step + 1e-10) + 1;
        if (count > 1000) throw ToolkitI18n.Error("toolkit.limit", locale);
        var contours = new List<LaserContour>(); var sheet = 1; var x = 0d; var y = 0d; var shelf = 0d;
        var factor = 1000 / request.ScaleDenominator;
        for (var layer = 0; layer < (int)count; layer++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var elevation = request.MinElevationM + layer * step;
            var loops = CutFootprint(mesh, elevation, locale, cancellationToken);
            if (loops.Count == 0) continue;
            var points = loops.SelectMany(p => p).ToArray();
            var min = new PointM(points.Min(p => p.X), points.Min(p => p.Y), elevation);
            var width = (points.Max(p => p.X) - min.X) * factor; var height = (points.Max(p => p.Y) - min.Y) * factor;
            if (width > request.SheetWidthMm + 1e-8 || height > request.SheetHeightMm + 1e-8) throw ToolkitI18n.Error("toolkit.sheet", locale);
            if (x + width > request.SheetWidthMm + 1e-8) { x = 0; y += shelf + request.GapMm; shelf = 0; }
            if (y + height > request.SheetHeightMm + 1e-8) { sheet++; x = 0; y = 0; shelf = 0; }
            contours.Add(new($"L{contours.Count + 1:D2}", elevation, loops, sheet, x, y, width, height, min));
            x += width + request.GapMm; shelf = Math.Max(shelf, height);
            if (contours.Sum(c => c.LoopsM.Sum(loop => (long)loop.Count)) > 200000) throw ToolkitI18n.Error("toolkit.limit", locale);
        }
        return new(step, contours.Count == 0 ? 0 : sheet, contours);
    }

    /// <summary>Boundary of the union of XY projections of triangles clipped above a cut plane.
    /// This closes each physical layer along the terrain footprint, rather than inventing a bounding rectangle.</summary>
    private static IReadOnlyList<IReadOnlyList<PointM>> CutFootprint(TerrainMesh mesh, double elevation, string locale, CancellationToken cancellationToken)
    {
        var span = Math.Max(mesh.VerticesM.Max(p => p.X) - mesh.VerticesM.Min(p => p.X), mesh.VerticesM.Max(p => p.Y) - mesh.VerticesM.Min(p => p.Y));
        var epsilon = Math.Max(1e-10, span * 1e-10); var origin = new PointM(mesh.VerticesM.Min(p => p.X), mesh.VerticesM.Min(p => p.Y));
        var vertices = new List<PointM>(); var lookup = new Dictionary<(long X, long Y), List<int>>();
        int Index(PointM point)
        {
            var key = ((long)Math.Round((point.X - origin.X) / epsilon), (long)Math.Round((point.Y - origin.Y) / epsilon));
            for (var dx = -1; dx <= 1; dx++) for (var dy = -1; dy <= 1; dy++) if (lookup.TryGetValue((key.Item1 + dx, key.Item2 + dy), out var candidates))
                foreach (var candidate in candidates) if ((vertices[candidate] - (point with { Z = elevation })).Length <= epsilon) return candidate;
            var index = vertices.Count; vertices.Add(point with { Z = elevation });
            if (!lookup.TryGetValue(key, out var list)) lookup[key] = list = [];
            list.Add(index); return index;
        }
        var edges = new Dictionary<(int A, int B), int>();
        foreach (var t in mesh.Triangles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PointM[] triangle = [mesh.VerticesM[t.A], mesh.VerticesM[t.B], mesh.VerticesM[t.C]]; var clipped = new List<PointM>();
            for (var i = 0; i < 3; i++)
            {
                var a = triangle[i]; var b = triangle[(i + 1) % 3]; var da = a.Z - elevation; var db = b.Z - elevation;
                if (da >= 0) clipped.Add(a);
                if ((da >= 0) != (db >= 0))
                {
                    // Canonical edge direction produces identical shared intersections even far from the origin.
                    if (a.X > b.X || a.X == b.X && (a.Y > b.Y || a.Y == b.Y && a.Z > b.Z)) (a,b)=(b,a);
                    clipped.Add(a + (b - a) * ((a.Z-elevation) / (a.Z-b.Z)));
                }
            }
            var indices = clipped.Select(Index).ToArray();
            if (indices.Distinct().Count() < 3) continue;
            for (var i = 0; i < indices.Length; i++)
            {
                var a = indices[i]; var b = indices[(i + 1) % indices.Length]; if (a == b) continue;
                var reverse = (b, a);
                if (edges.TryGetValue(reverse, out var opposite) && opposite > 0) { if (opposite == 1) edges.Remove(reverse); else edges[reverse]--; }
                else edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
            }
        }
        if (edges.Values.Any(count => count != 1)) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var remaining = edges.Keys.ToHashSet(); var adjacency = remaining.GroupBy(e => e.A).ToDictionary(g => g.Key, g => g.Select(e => e.B).ToHashSet());
        var pending = new Queue<(int A, int B)>(remaining.OrderBy(e => e.A).ThenBy(e => e.B));
        var loops = new List<IReadOnlyList<PointM>>();
        while (remaining.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (pending.Count > 0 && !remaining.Contains(pending.Peek())) pending.Dequeue();
            var first = pending.Dequeue(); var loop = new List<PointM> { vertices[first.A] }; var edge = first;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!remaining.Remove(edge)) throw ToolkitI18n.Error("toolkit.degenerate", locale);
                adjacency[edge.A].Remove(edge.B);
                loop.Add(vertices[edge.B]); if (edge.B == first.A) break;
                if (!adjacency.TryGetValue(edge.B, out var next) || next.Count == 0) throw ToolkitI18n.Error("toolkit.degenerate", locale);
                var incoming=vertices[edge.B]-vertices[edge.A];
                // Separate islands touching at a single vertex by following the first counterclockwise boundary.
                double Turn(int target)
                {
                    var outgoing=vertices[target]-vertices[edge.B];
                    var angle=Math.Atan2(PointM.Cross(incoming,outgoing).Z,PointM.Dot(incoming,outgoing));
                    return angle<0 ? angle+2*Math.PI : angle;
                }
                edge = (edge.B, next.OrderBy(Turn).ThenBy(v=>v).First());
            }
            if (loop.Count >= 4) loops.Add(loop);
        }
        return loops;
    }
}
