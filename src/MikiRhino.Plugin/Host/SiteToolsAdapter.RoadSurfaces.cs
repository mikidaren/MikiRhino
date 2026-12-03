using MikiRhino.Tools.Site.Engines;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed partial class SiteToolsAdapter
{
    private Brep[] RoadSurfaces(RoadSurfacePlan plan, double scale, double tolerance, CancellationToken token)
    {
        if (plan.WidthM * scale <= 10 * tolerance) throw SiteHostMessages.Error("geometry", locale);
        var z = plan.ElevationM * scale;
        var plane = new Plane(new Point3d(0, 0, z), Vector3d.ZAxis);
        var pieces = new List<Brep>();
        Brep[]? result = null;
        try
        {
            foreach (var ring in plan.Strips)
            {
                token.ThrowIfCancellationRequested();
                using var outline = new PolylineCurve(ring.Select(p => new Point3d(p.X * scale, p.Y * scale, z)));
                AddPiece(outline);
            }
            foreach (var centre in plan.RoundJoins)
            {
                token.ThrowIfCancellationRequested();
                using var circle = new Circle(new Point3d(centre.X * scale, centre.Y * scale, z), plan.WidthM * scale / 2).ToNurbsCurve();
                AddPiece(circle);
            }
            token.ThrowIfCancellationRequested();
            if (pieces.Count == 1) result = [(Brep)pieces[0].Duplicate()];
            else result = Brep.CreatePlanarUnion(pieces, plane, tolerance);
            if (result is not { Length: > 0 } || result.Any(b => !b.IsValid || !b.GetBoundingBox(true).IsValid))
                throw SiteHostMessages.Error("geometry", locale);
            token.ThrowIfCancellationRequested();
            var output = result;
            result = null;
            return output;
        }
        finally
        {
            foreach (var piece in pieces) piece.Dispose();
            if (result is not null) foreach (var surface in result) surface.Dispose();
        }

        void AddPiece(Curve outline)
        {
            if (!outline.IsValid || !outline.IsClosed) throw SiteHostMessages.Error("geometry", locale);
            var faces = Brep.CreatePlanarBreps(outline, tolerance);
            if (faces is not { Length: > 0 }) throw SiteHostMessages.Error("geometry", locale);
            pieces.AddRange(faces);
            if (faces.Any(face => !face.IsValid)) throw SiteHostMessages.Error("geometry", locale);
        }
    }
}
