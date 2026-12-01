using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Localization;
using MikiRhino.OpenBim.Models;
using Rhino;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace MikiRhino.Plugin.Host;

/// <summary>All project coordinates are metres; conversion happens exactly once at the native boundary.</summary>
internal sealed class OpenBimGeometry(RhinoDoc doc, BuildingProject project)
{
    internal ProjectUnits Units { get; } = new(doc.ModelUnitSystem is UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits
        ? throw OpenBimI18n.Error("openbim.geometry") : RhinoMath.UnitScale(UnitSystem.Meters, doc.ModelUnitSystem));
    internal double Scale => Units.UnitsPerMetre;
    private double Tol => doc.ModelAbsoluteTolerance;
    private double Z(string level) => project.Levels.Single(l => l.Id == level).ElevationM;
    private Point3d Pt(Point2 p, double z) => new(Units.Length(p.X), Units.Length(p.Y), Units.Length(z));
    private PolylineCurve Ring(Point2[] p, double z) => new(p.Append(p[0]).Select(v => Pt(v, z)));
    private void Feature(double metres)
    {
        if (metres * Scale <= Tol) throw OpenBimI18n.Error("openbim.geometry");
    }
    private Brep Solid(Point2[] p, double z, double height)
    {
        Feature(Math.Abs(height));
        foreach (var edge in PolygonGeometry2D.Edges(p)) Feature(edge.A.Distance(edge.B));
        using var outline = Ring(p, z);
        var plane = new Plane(Pt(default, z), Vector3d.ZAxis);
        using var extrusion = Extrusion.Create(outline, plane, Units.Length(height), true) ?? throw OpenBimI18n.Error("openbim.geometry");
        var brep = extrusion.ToBrep(true);
        if (brep.SolidOrientation == BrepSolidOrientation.Inward) brep.Flip();
        return brep;
    }
    internal GeometryBase Build(IElement element)
    {
        return element switch
        {
            Level l => Ring(l.Envelope, l.ElevationM),
            Grid g => new LineCurve(Pt(g.Start, 0), Pt(g.End, 0)),
            SpacePolygon s => Ring(s.Vertices, Z(s.LevelId)),
            SlabElement s => Solid(s.Vertices, Z(s.LevelId) - s.ThicknessM, s.ThicknessM),
            WallSegment w => Wall(w),
            Opening o => OpeningOutline(o),
            StairLink s => Stair(s),
            ComponentType t => Solid([new(0, 0), new(t.WidthM, 0), new(t.WidthM, t.DepthM), new(0, t.DepthM)], 0, t.HeightM),
            _ => throw OpenBimI18n.Error()
        };
    }
    internal double? InspectCurve(IElement element, Curve curve)
    {
        using var expected = (Curve)Build(element);
        if (!curve.TryGetPolyline(out var actual) || !expected.TryGetPolyline(out var wanted) ||
            actual.Count != wanted.Count || actual.Where((p, i) => p.DistanceTo(wanted[i]) > Tol).Any())
            throw OpenBimI18n.Error("openbim.drift", element.Id);
        if (element is Grid) return null;
        if (!curve.IsClosed) throw OpenBimI18n.Error("openbim.drift", element.Id);
        using var metrics = AreaMassProperties.Compute(curve);
        if (metrics == null || !double.IsFinite(metrics.Area) || metrics.Area <= 0)
            throw OpenBimI18n.Error("openbim.drift", element.Id);
        return metrics.Area / (Scale * Scale);
    }

    internal Transform Placement(ComponentInstance i)
    {
        var at = Pt(i.Position, Z(i.LevelId));
        return Transform.Translation(at.X, at.Y, at.Z) * Transform.Rotation(RhinoMath.ToRadians(i.RotationDegrees), Vector3d.ZAxis, Point3d.Origin);
    }
    private PolylineCurve OpeningOutline(Opening o)
    {
        var w = project.Walls.Single(w => w.Id == o.HostWallId);
        var axis = (w.End - w.Start) * (1 / w.Start.Distance(w.End));
        var start = w.Start + axis * o.OffsetM;
        var end = start + axis * o.ClearWidthM;
        var z = Z(w.LevelId) + o.SillHeightM;
        return new([Pt(start, z), Pt(end, z), Pt(end, z + o.ClearHeightM), Pt(start, z + o.ClearHeightM), Pt(start, z)]);
    }
    private Brep Wall(WallSegment w)
    {
        Feature(w.ThicknessM);
        var result = Solid(SpatialReviewEngine.WallFootprint(w), Z(w.LevelId), w.HeightM);
        var length = w.Start.Distance(w.End);
        var axis = (w.End - w.Start) * (1 / length);
        var extra = 4 * Tol / Scale;
        try
        {
            foreach (var o in project.Openings.Where(o => o.HostWallId == w.Id).OrderBy(o => o.Id, StringComparer.Ordinal))
            {
                Feature(o.ClearWidthM); Feature(o.ClearHeightM);
                var start = o.OffsetM == 0 ? -extra : o.OffsetM;
                var end = o.OffsetM + o.ClearWidthM;
                if (Math.Abs(end - length) < 1e-10) end += extra;
                var low = o.SillHeightM == 0 ? -extra : o.SillHeightM;
                var high = o.SillHeightM + o.ClearHeightM;
                if (Math.Abs(high - w.HeightM) < 1e-10) high += extra;
                var cut = w with { Start = w.Start + axis * start, End = w.Start + axis * end, ThicknessM = w.ThicknessM + 2 * extra };
                using var cutter = Solid(SpatialReviewEngine.WallFootprint(cut), Z(w.LevelId) + low, high - low);
                var parts = Brep.CreateBooleanDifference(result, cutter, Tol);
                if (parts is not { Length: > 0 } || parts.Any(part => !part.IsValid || !part.IsSolid))
                {
                    foreach (var part in parts ?? []) part.Dispose();
                    throw OpenBimI18n.Error("openbim.geometry", o.Id);
                }
                result.Dispose();
                result = parts[0];
                foreach (var shell in parts.Skip(1))
                {
                    result.Append(shell);
                    shell.Dispose();
                }
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }
    internal bool Through(Brep wall, WallSegment w, Opening o)
    {
        var axis = (w.End - w.Start) * (1 / w.Start.Distance(w.End));
        var normal = new Point2(-axis.Y, axis.X) * (w.ThicknessM / 2 + 4 * Tol / Scale);
        foreach (var x in new[] { 0.1, 0.5, 0.9 })
            foreach (var h in new[] { 0.1, 0.5, 0.9 })
            {
                var mid = w.Start + axis * (o.OffsetM + o.ClearWidthM * x);
                var z = Z(w.LevelId) + o.SillHeightM + o.ClearHeightM * h;
                using var ray = new LineCurve(Pt(mid - normal, z), Pt(mid + normal, z));
                var success = Intersection.CurveBrep(ray, wall, Tol, out var overlaps, out var hits);
                foreach (var curve in overlaps ?? []) curve.Dispose();
                if (!success || overlaps is not { Length: 0 } || hits is not { Length: 0 }) return false;
            }
        return true;
    }

    // Pick the midpoint of a wide interior chord, also for concave landing spaces.
    private static (Point2 Middle, double Width) Landing(Point2[] ring)
    {
        var ys = ring.Select(p => p.Y).Distinct().Order().ToArray();
        var best = (Middle: default(Point2), Width: 0d);
        for (var k = 1; k < ys.Length; k++)
        {
            var y = (ys[k - 1] + ys[k]) / 2;
            var xs = PolygonGeometry2D.Edges(ring).Where(e => (e.A.Y > y) != (e.B.Y > y))
                .Select(e => e.A.X + (y - e.A.Y) * (e.B.X - e.A.X) / (e.B.Y - e.A.Y)).Order().ToArray();
            for (var i = 0; i + 1 < xs.Length; i += 2)
                if (xs[i + 1] - xs[i] > best.Width) best = (new((xs[i] + xs[i + 1]) / 2, y), xs[i + 1] - xs[i]);
        }
        return best;
    }
    private Brep Stair(StairLink s)
    {
        var a = Landing(project.Spaces.Single(r => r.Id == s.LandingSpaceIds[0]).Vertices);
        var b = Landing(project.Spaces.Single(r => r.Id == s.LandingSpaceIds[1]).Vertices);
        var start = a.Middle;
        var end = b.Middle;
        if (start.Distance(end) * Scale <= Tol)
        {
            start -= new Point2(a.Width / 4, 0); end += new Point2(b.Width / 4, 0);
        }
        var z0 = Z(s.FromLevelId);
        var z1 = Z(s.ToLevelId);
        if (z1 < z0) { (start, end) = (end, start); (z0, z1) = (z1, z0); }
        var rise = z1 - z0;
        Feature(rise); Feature(s.WidthM);
        var steps = Math.Ceiling(rise / 0.18);
        if (steps > 10000) throw OpenBimI18n.Error("openbim.geometry", s.Id);
        var axis = (end - start) * (1 / start.Distance(end));
        var side = new Point2(-axis.Y, axis.X);
        start -= side * (s.WidthM / 2); end -= side * (s.WidthM / 2);
        var points = new List<Point3d> { Pt(start, z0) };
        for (var i = 1; i <= steps; i++)
        {
            points.Add(Pt(start + (end - start) * ((i - 1) / steps), z0 + rise * i / steps));
            points.Add(Pt(start + (end - start) * (i / steps), z0 + rise * i / steps));
        }
        points.Add(Pt(end, z0)); points.Add(points[0]);
        using var profile = new PolylineCurve(points);
        var plane = new Plane(points[0], new Vector3d(side.X, side.Y, 0));
        using var extrusion = Extrusion.Create(profile, plane, Units.Length(s.WidthM), true) ?? throw OpenBimI18n.Error("openbim.geometry", s.Id);
        return extrusion.ToBrep(true);
    }
}
