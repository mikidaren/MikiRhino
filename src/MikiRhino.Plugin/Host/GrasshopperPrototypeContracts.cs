using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private IReadOnlyList<GhContractCheck> ContractChecks(RhinoDoc doc, GhGraphRecipe recipe,
        IReadOnlyList<string> nodes, IEnumerable<(string NodeId, GeometryBase Geometry)> readback, CancellationToken token)
    {
        var u = RhinoMath.UnitScale(UnitSystem.Meters, doc.ModelUnitSystem);
        if (!double.IsFinite(u) || u <= 0 || doc.ModelUnitSystem is UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits)
            throw Error("gh.readbackFailed");
        var groups = readback.ToLookup(x => x.NodeId, x => x.Geometry, StringComparer.Ordinal);
        var observations = new List<GhBakeObservation>();
        foreach (var node in nodes)
        {
            token.ThrowIfCancellationRequested();
            var objects = groups[node].ToArray();
            var bounds = BoundingBox.Empty;
            var valid = objects.All(g => g.IsValid && g.GetBoundingBox(true).IsValid);
            if (valid) foreach (var g in objects) bounds.Union(g.GetBoundingBox(true));
            observations.Add(new(node, objects.Length, valid,
                objects.All(g => g is Brep { IsSolid: true, IsValid: true }),
                bounds.IsValid ? (bounds.Max.Z - bounds.Min.Z) / u : null));
        }
        double? clearance = null;
        var rule = recipe.Contracts?.SingleOrDefault(c => c.Kind == "core-clearance");
        if (rule?.OtherNodeId is { } facade && groups[rule.NodeId].ToArray() is [Brep core] &&
            core.IsValid && core.IsSolid && groups[facade].OfType<Brep>().ToArray() is { Length: > 0 } envelope &&
            envelope.Length == groups[facade].Count() && envelope.All(b => b.IsValid))
            clearance = ClearanceLowerBound(core, envelope, u, doc.ModelAbsoluteTolerance, token);
        return GhPrototypeContracts.Evaluate(recipe, observations, doc.ModelAbsoluteTolerance / u, clearance, locale);
    }

    // Distance to a fixed surface is 1-Lipschitz. Sampling a vertical axis and
    // subtracting half the largest sample spacing bounds the entire axis interval.
    // Subtract the radial bound enclosing the actual core and document tolerance.
    // This is conservative, not an exact minimum-distance solver.
    private static double? ClearanceLowerBound(Brep core, IReadOnlyList<Brep> envelope, double u, double tolerance, CancellationToken token)
    {
        var box = core.GetBoundingBox(true);
        if (!box.IsValid || !double.IsFinite(tolerance) || tolerance <= 0) return null;
        var halfX = (box.Max.X - box.Min.X) / 2;
        var halfY = (box.Max.Y - box.Min.Y) / 2;
        var radius = Math.Sqrt(halfX * halfX + halfY * halfY);
        var height = box.Max.Z - box.Min.Z;
        if (!double.IsFinite(radius) || !double.IsFinite(height) || height <= 0) return null;
        var segments = (int)Math.Clamp(Math.Ceiling(height / (0.25 * u)), 1, 1200);
        var step = height / segments;
        var min = double.PositiveInfinity;
        for (var i = 0; i <= segments; i++)
        {
            token.ThrowIfCancellationRequested();
            var point = new Point3d(box.Center.X, box.Center.Y, box.Min.Z + i * step);
            foreach (var surface in envelope)
            {
                var closest = surface.ClosestPoint(point);
                if (!closest.IsValid) return null;
                var distance = point.DistanceTo(closest);
                if (!double.IsFinite(distance)) return null;
                min = Math.Min(min, distance);
            }
        }
        var bound = (min - step / 2 - radius - 2 * tolerance) / u;
        return double.IsFinite(bound) ? Math.Max(0, bound) : null;
    }
}
