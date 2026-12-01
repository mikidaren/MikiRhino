using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace MikiRhino.Plugin.Host;

/// <summary>One world-space mesh / ray acceleration structure for the lifetime of a bound analysis.</summary>
internal sealed class AnalysisScene(RhinoDoc doc, double metresPerUnit, string locale, CancellationToken token) : IRayOccludeQuery, IDisposable
{
    private const int MaxFaces = 500_000;
    private readonly Mesh _scene = new();
    private int _objects;
    private bool _built;
    private InvalidOperationException Invalid() => AnalysisI18n.Error("analysis.scene", locale);

    private void Build()
    {
        if (_built) return;
        _scene.Vertices.UseDoublePrecisionVertices = true;
        foreach (var obj in RhinoCadHost.Objects(doc))
        {
            token.ThrowIfCancellationRequested();
            if (!obj.IsInstanceDefinitionGeometry && obj.Attributes.Space == ActiveSpace.ModelSpace)
                Append(obj, Transform.Identity, []);
        }
        _built = true;
    }

    private void Append(RhinoObject obj, Transform world, HashSet<Guid> path)
    {
        token.ThrowIfCancellationRequested();
        if (++_objects > 20_000) throw Invalid();
        if (obj is InstanceObject instance)
        {
            var definition = instance.InstanceDefinition;
            if (definition is null || path.Count >= 32 || !path.Add(definition.Id)) throw Invalid();
            foreach (var child in definition.GetObjects()) Append(child, world * instance.InstanceXform, path);
            path.Remove(definition.Id);
            return;
        }
        if (obj.Geometry is Mesh mesh) { AppendMesh(mesh, world); return; }
        if (obj.Geometry is not (Brep or Extrusion or Surface)) return;
        var meshes = obj.GetMeshes(MeshType.Render);
        if (meshes is not { Length: > 0 })
        {
            using var converted = obj.Geometry switch { Extrusion extrusion => extrusion.ToBrep(true), Surface surface => surface.ToBrep(), _ => null };
            var brep = converted ?? obj.Geometry as Brep ?? throw Invalid();
            if (!brep.IsValid || brep.Faces.Count > 8192) throw Invalid();
            using var parameters = new MeshingParameters { Tolerance = doc.ModelAbsoluteTolerance, GridMaxCount = 1024 };
            meshes = Mesh.CreateFromBrep(brep, parameters);
        }
        if (meshes is not { Length: > 0 }) throw Invalid();
        try { foreach (var part in meshes) AppendMesh(part, world); }
        finally { foreach (var part in meshes) part?.Dispose(); }
    }

    private void AppendMesh(Mesh source, Transform world)
    {
        token.ThrowIfCancellationRequested();
        if (source is null || source.Faces.Count < 1 || source.Faces.Count > MaxFaces - _scene.Faces.Count ||
            source.Vertices.Count > 3 * MaxFaces - _scene.Vertices.Count || !source.IsValid) throw Invalid();
        using var part = source.DuplicateMesh();
        part.Vertices.UseDoublePrecisionVertices = true;
        if (!part.Transform(world)) throw Invalid();
        _scene.Append(part);
    }

    public bool IsOccluded(AnalysisSamplePoint sample, Vector3D direction, double maxDistanceM)
    {
        var normal = new Vector3d(sample.Normal.X, sample.Normal.Y, sample.Normal.Z);
        if (!normal.Unitize()) throw Invalid();
        return Cast(sample.Position, normal, direction, maxDistanceM);
    }

    public bool IsOccluded(CadPoint origin, Vector3D direction, double maxDistanceM) =>
        Cast(origin, new(direction.X, direction.Y, direction.Z), direction, maxDistanceM);

    private bool Cast(CadPoint origin, Vector3d offsetNormal, Vector3D unit, double maxDistanceM)
    {
        token.ThrowIfCancellationRequested(); Build();
        if (_scene.Faces.Count == 0) return false;
        var start = new Point3d(origin.X / metresPerUnit, origin.Y / metresPerUnit, origin.Z / metresPerUnit);
        var direction = new Vector3d(unit.X, unit.Y, unit.Z);
        var tolerance = doc.ModelAbsoluteTolerance;
        var offset = 2 * tolerance * offsetNormal;
        var length = maxDistanceM / metresPerUnit;
        if (double.IsFinite(length))
        {
            if (length <= 3 * tolerance) return false;
            // Preserve the exact landmark endpoint when moving the ray off its source face.
            direction = direction * length - offset;
            length = direction.Length;
            if (!direction.Unitize()) throw Invalid();
        }
        var hit = Intersection.MeshRay(_scene, new Ray3d(start + offset, direction));
        return hit >= 0 && hit < length - tolerance;
    }

    public void Dispose() => _scene.Dispose();
}
