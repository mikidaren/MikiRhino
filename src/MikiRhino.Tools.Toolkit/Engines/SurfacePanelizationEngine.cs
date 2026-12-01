using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Toolkit.Localization;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Engines;

public static class SurfacePanelizationEngine
{
    private readonly record struct Uv(double U, double V);
    public static PanelizationResult Generate(PanelizationRequest request, Func<double, double, PointM> surface,
        string locale = "en", CancellationToken cancellationToken = default)
    {
        if (request.UCount is < 1 or > 80 || request.VCount is < 1 or > 80 || !Enum.IsDefined(request.Pattern) ||
            !double.IsFinite(request.FrameOffsetM) || request.FrameOffsetM < 0 || !double.IsFinite(request.TrussDepthM) || request.TrussDepthM <= 0 ||
            !double.IsFinite(request.MaxDeviationMm) || request.MaxDeviationMm < 0) throw ToolkitI18n.Error("toolkit.invalid", locale);
        var polygons = new List<IReadOnlyList<Uv>>();
        void Add(params Uv[] vertices)
        {
            var clipped = Clip(vertices);
            if (clipped.Count < 3) return;
            if (polygons.Count == 4000) throw ToolkitI18n.Error("toolkit.limit", locale);
            polygons.Add(clipped);
        }
        var du = 1d / request.UCount; var dv = 1d / request.VCount;
        if (request.Pattern == PanelPattern.Hexagonal)
        {
            // A pointy-hex tessellation, clipped exactly to the UV domain (including boundary cells).
            var h = 1d / (.75 * request.VCount);
            for (var row = 0; row <= request.VCount; row++)
                for (var col = 0; col <= request.UCount; col++)
                {
                    var x = (col + (row % 2) * .5) * du; var y = row * .75 * h;
                    Add(new(x, y - h / 2), new(x + du / 2, y - h / 4), new(x + du / 2, y + h / 4),
                        new(x, y + h / 2), new(x - du / 2, y + h / 4), new(x - du / 2, y - h / 4));
                }
        }
        else for (var j = 0; j < request.VCount; j++)
            for (var i = 0; i < request.UCount + (request.Pattern == PanelPattern.Staggered && j % 2 == 1 ? 1 : 0); i++)
            {
                var shift = request.Pattern == PanelPattern.Staggered && j % 2 == 1 ? -.5 : 0;
                var a = new Uv((i + shift) * du, j * dv); var b = new Uv((i + 1 + shift) * du, j * dv);
                var c = new Uv(b.U, (j + 1) * dv); var d = new Uv(a.U, c.V);
                if (request.Pattern == PanelPattern.Diagrid)
                {
                    if ((i + j) % 2 == 0) { Add(a, b, c); Add(a, c, d); }
                    else { Add(a, b, d); Add(b, c, d); }
                }
                else Add(a, b, c, d);
            }
        var panels = new List<PanelPolygon>();
        foreach (var polygon in polygons)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vertices = polygon.Select(p => surface(p.U, p.V)).ToArray();
            var (center, normal, deviation) = FitPlane(vertices, locale);
            IReadOnlyList<SegmentM> struts = request.Pattern == PanelPattern.SpaceTruss
                ? vertices.Select(p => new SegmentM(p, center - normal * request.TrussDepthM)).ToArray() : [];
            panels.Add(new($"P{panels.Count + 1:D4}", vertices, request.FrameOffsetM > 0 ? Inset(vertices, center, normal, request.FrameOffsetM, locale) : [], struts, deviation * 1000));
        }
        return new(panels, Audit(panels.Select(p => (p.Id, p.VerticesM)).ToArray(), request.MaxDeviationMm, locale));
    }

    public static PlanarityAudit Audit(IReadOnlyList<(string Id, IReadOnlyList<PointM> Vertices)> panels, double maxDeviationMm = 5, string locale = "en")
    {
        if (panels.Count is < 1 or > 4000 || !double.IsFinite(maxDeviationMm) || maxDeviationMm < 0) throw ToolkitI18n.Error("toolkit.invalid", locale);
        var callouts = new List<HudCallout>(); var max = 0d;
        foreach (var (id, vertices) in panels)
        {
            var (center, _, deviation) = FitPlane(vertices, locale); var mm = deviation * 1000;
            max = Math.Max(max, mm);
            if (mm > maxDeviationMm) callouts.Add(new(Guid.TryParse(id, out var objectId) ? objectId : null,
                new(center.X, center.Y, center.Z), ToolkitI18n.Text("toolkit.warped", locale, id, mm), HudSeverity.Error));
        }
        return new(panels.Count, panels.Count - callouts.Count, callouts.Count, max, callouts);
    }

    /// <summary>Symmetric Jacobi eigensolve: the least-eigenvalue covariance vector is the least-squares plane normal.</summary>
    public static (PointM Center, PointM Normal, double DeviationM) FitPlane(IReadOnlyList<PointM> vertices, string locale = "en")
    {
        if (vertices.Count < 3 || vertices.Any(p => !p.IsFinite)) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var center = PointM.Mean(vertices); var scale = vertices.Max(p => (p - center).Length);
        if (scale <= 1e-12 || !double.IsFinite(scale)) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var a = new double[3, 3]; var vectors = new double[3, 3];
        for (var i = 0; i < 3; i++) vectors[i, i] = 1;
        var orientation = default(PointM);
        for (var k = 0; k < vertices.Count; k++)
        {
            var p = (vertices[k] - center) / scale; double[] x = [p.X, p.Y, p.Z];
            for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) a[i, j] += x[i] * x[j];
            orientation += PointM.Cross(p, (vertices[(k + 1) % vertices.Count] - center) / scale);
        }
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var p = 0; var q = 1;
            for (var i = 0; i < 3; i++) for (var j = i + 1; j < 3; j++) if (Math.Abs(a[i, j]) > Math.Abs(a[p, q])) { p = i; q = j; }
            if (Math.Abs(a[p, q]) < 1e-15) break;
            var angle = .5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]); var c = Math.Cos(angle); var s = Math.Sin(angle);
            var pp = a[p, p]; var qq = a[q, q]; var pq = a[p, q];
            for (var k = 0; k < 3; k++) if (k != p && k != q)
            {
                var kp = a[k, p]; var kq = a[k, q]; a[k, p] = a[p, k] = c * kp - s * kq; a[k, q] = a[q, k] = s * kp + c * kq;
            }
            a[p, p] = c * c * pp - 2 * s * c * pq + s * s * qq;
            a[q, q] = s * s * pp + 2 * s * c * pq + c * c * qq; a[p, q] = a[q, p] = 0;
            for (var k = 0; k < 3; k++) { var vp = vectors[k, p]; var vq = vectors[k, q]; vectors[k, p] = c * vp - s * vq; vectors[k, q] = s * vp + c * vq; }
        }
        var order = Enumerable.Range(0, 3).OrderBy(i => a[i, i]).ToArray();
        if (a[order[1], order[1]] < 1e-18 || orientation.Length < 1e-14) throw ToolkitI18n.Error("toolkit.degenerate", locale);
        var index = order[0]; var normal = new PointM(vectors[0, index], vectors[1, index], vectors[2, index]).Unit;
        if (PointM.Dot(normal, orientation) < 0) normal *= -1;
        return (center, normal, vertices.Max(p => Math.Abs(PointM.Dot(p - center, normal))));
    }

    private static IReadOnlyList<PointM> Inset(PointM[] vertices, PointM center, PointM normal, double offset, string locale)
    {
        var x = (vertices[1] - vertices[0]); x = (x - normal * PointM.Dot(x, normal)).Unit; var y = PointM.Cross(normal, x);
        var points = vertices.Select(p => new PointM(PointM.Dot(p - center, x), PointM.Dot(p - center, y))).ToArray();
        var inner = new List<PointM>();
        for (var i = 0; i < points.Length; i++)
        {
            var before = points[(i + points.Length - 1) % points.Length]; var current = points[i]; var after = points[(i + 1) % points.Length];
            var d1 = (current - before).Unit; var d2 = (after - current).Unit;
            var p1 = current + new PointM(-d1.Y, d1.X) * offset; var p2 = current + new PointM(-d2.Y, d2.X) * offset;
            var cross = PointM.Cross(d1, d2).Z;
            if (cross <= 1e-12) throw ToolkitI18n.Error("toolkit.frame", locale);
            inner.Add(p1 + d1 * (PointM.Cross(p2 - p1, d2).Z / cross));
        }
        for (var i = 0; i < points.Length; i++)
        {
            var edge = (points[(i + 1) % points.Length] - points[i]).Unit;
            if (inner.Any(p => PointM.Cross(edge, p - points[i]).Z < offset - Math.Max(1e-10, offset * 1e-9))) throw ToolkitI18n.Error("toolkit.frame", locale);
            if ((inner[(i + 1) % inner.Count] - inner[i]).Length < 1e-10) throw ToolkitI18n.Error("toolkit.frame", locale);
        }
        return inner.Select(p => center + x * p.X + y * p.Y).ToArray();
    }

    private static IReadOnlyList<Uv> Clip(IReadOnlyList<Uv> input)
    {
        var polygon = input.ToList();
        for (var side = 0; side < 4; side++)
        {
            var output = new List<Uv>();
            double Signed(Uv p) => side switch { 0 => p.U, 1 => 1 - p.U, 2 => p.V, _ => 1 - p.V };
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count]; var da = Signed(a); var db = Signed(b);
                if (da >= 0) output.Add(a);
                if ((da >= 0) != (db >= 0)) { var t = da / (da - db); output.Add(new(a.U + t * (b.U - a.U), a.V + t * (b.V - a.V))); }
            }
            polygon = output;
        }
        var result = new List<Uv>();
        foreach (var p in polygon) if (result.Count == 0 || Math.Abs(p.U - result[^1].U) + Math.Abs(p.V - result[^1].V) > 1e-12) result.Add(p);
        if (result.Count > 1 && Math.Abs(result[0].U - result[^1].U) + Math.Abs(result[0].V - result[^1].V) <= 1e-12) result.RemoveAt(result.Count - 1);
        return result;
    }
}
