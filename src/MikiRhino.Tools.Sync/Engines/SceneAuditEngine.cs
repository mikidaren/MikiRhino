using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Engines;

public static class SceneAuditEngine
{
    public static SceneAuditReport Audit(SceneAuditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var occupied = input.Objects.Select(x => x.LayerId).Concat(input.Layers.Select(x => x.ParentId)).ToHashSet();
        var objects = input.Objects.OrderBy(x => x.Id).ToArray();
        return new(input.Layers.Where(x => !occupied.Contains(x.Id)).Select(x => x.Id).Order().ToArray(),
            objects.Where(x => !x.IsValid || x.NakedEdgeCount > 0).Select(x => new GeometryIssue(x.Id, x.IsValid, x.NakedEdgeCount)).ToArray(),
            objects.Where(x => string.IsNullOrWhiteSpace(x.Name)).Select(x => x.Id).ToArray(),
            objects.Where(x => IsMicro(x, input.Tolerance)).Select(x => x.Id).ToArray(),
            input.Blocks.Where(x => !string.IsNullOrWhiteSpace(x.GeometrySignature))
                .GroupBy(x => x.GeometrySignature, StringComparer.Ordinal).Where(x => x.Count() > 1)
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new DuplicateBlockGroup(x.Key, x.Select(b => b.Id).Order().ToArray())).ToArray(),
            input.Layers.Where(x => x.Name != SyncNaming.Clean(x.Name, "layer"))
                .Select(x => new NamingViolation("layer", x.Id, x.Name))
                .Concat(objects.Where(x => x.Name != SyncNaming.Clean(x.Name, "object"))
                    .Select(x => new NamingViolation("object", x.Id, x.Name)))
                .OrderBy(x => x.EntityKind, StringComparer.Ordinal).ThenBy(x => x.EntityId).ToArray());
    }

    private static bool IsMicro(SceneObject obj, double tolerance)
    {
        if (!double.IsFinite(tolerance) || tolerance <= 0) return false;
        if (obj.BoundingBoxDiagonal is { } diagonal && double.IsFinite(diagonal) && diagonal >= 0)
            return diagonal < tolerance;
        // A planar surface or curve has zero volume regardless of its size.
        return obj.BoundingBoxVolume is { } volume && volume > 0 && double.IsFinite(volume) && Math.Cbrt(volume) < tolerance;
    }
}
