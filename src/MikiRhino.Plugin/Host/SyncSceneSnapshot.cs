using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Tools.Sync.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;
using Rhino.Runtime;

namespace MikiRhino.Plugin.Host;

internal sealed record SyncRoleHints(string? Role, string? Source, string LayerPath, string? Material,
    string? Orientation, string? OrientationSource);

/// <summary>Captures native geometry and attributes, including hidden/locked objects and definition members.</summary>
internal static class SyncSceneSnapshot
{
    private static readonly SerializationOptions Serialization = new()
    { RhinoVersion = 8, WriteUserData = true, WriteRenderMeshes = false, WriteAnalysisMeshes = false };

    public static SceneAuditInput Capture(RhinoDoc document, CancellationToken cancellationToken)
    {
        var definitions = document.InstanceDefinitions.Where(x => !x.IsDeleted).OrderBy(x => x.Id).ToArray();
        var layers = document.Layers.Where(x => !x.IsDeleted).OrderBy(x => x.Id).Select(x => new SceneLayer(
            x.Id, x.Name, x.FullPath, x.ParentLayerId, x.Index == document.Layers.CurrentLayerIndex,
            x.IsReference || x.IsReferenceParentLayer, Fingerprint(x))).ToArray();
        var objects = new List<SceneObject>();
        foreach (var obj in RhinoCadHost.Objects(document).Concat(definitions.SelectMany(x => x.GetObjects())).DistinctBy(x => x.Id).OrderBy(x => x.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var geometry = obj.Geometry;
            var box = geometry.GetBoundingBox(true);
            var hints = Hints(document, obj);
            var naked = NakedEdges(geometry);
            objects.Add(new(obj.Id, obj.Attributes.Name ?? "", document.Layers[obj.Attributes.LayerIndex]?.Id ?? Guid.Empty,
                hints.LayerPath, geometry.GetType().Name, geometry.IsValid, naked,
                box.IsValid ? Finite(box.Volume) : null, box.IsValid ? Finite(box.Diagonal.Length) : null,
                geometry is InstanceReferenceGeometry instance ? instance.ParentIdefId : null,
                RoleTag: hints.Role, CanModify: !obj.IsReference && !obj.IsLocked,
                IsDefinitionObject: obj.IsInstanceDefinitionGeometry, GeometrySignature: Fingerprint(geometry),
                AttributesSignature: AttributesFingerprint(obj.Attributes), RoleSource: hints.Source,
                MaterialName: hints.Material, OrientationHint: hints.Orientation));
        }
        var blocks = definitions.Select(definition =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var members = definition.GetObjects();
            var editable = IsEditable(definition) && members.All(x => x.Geometry.IsValid) &&
                definition.GetContainers().All(IsEditable) && definition.GetReferences(1).All(x => !x.IsReference && !x.IsLocked);
            var metadata = JsonSerializer.Serialize(new { definition.Description, definition.Url, definition.UrlDescription,
                UserStrings = definition.GetUserStrings()?.AllKeys.Order(StringComparer.Ordinal)
                    .Select(key => new { Key = key, Value = definition.GetUserString(key) }).ToArray() });
            var signature = members.Length == 0 ? "" : Hash(metadata + "\n" + string.Join("\n", members.Select(MemberFingerprint).Order(StringComparer.Ordinal)));
            return new SceneBlock(definition.Id, definition.Name, signature, editable,
                members.Select(x => x.Geometry).OfType<InstanceReferenceGeometry>().Select(x => x.ParentIdefId).Distinct().Order().ToArray(),
                definition.GetReferences(0).Select(x => x.Id).Order().ToArray());
        }).ToArray();
        var materialState = string.Join("\n", document.Materials.Where(x => !x.IsDeleted).OrderBy(x => x.Id).Select(Fingerprint));
        var properties = document.ModelRelativeTolerance.ToString("R", CultureInfo.InvariantCulture) + "/" +
            document.ModelAngleToleranceRadians.ToString("R", CultureInfo.InvariantCulture);
        return new(document.RuntimeSerialNumber, document.ModelUnitSystem.ToString(), document.ModelAbsoluteTolerance,
            layers, objects, blocks, Hash(properties + "\n" + materialState));
    }

    public static bool IsEditable(InstanceDefinition definition) => !definition.IsDeleted && !definition.IsReference &&
        definition.UpdateType == InstanceDefinitionUpdateType.Static;

    public static string AttributesFingerprint(ObjectAttributes attributes)
    {
        using var copy = attributes.Duplicate();
        copy.ObjectId = Guid.Empty; // Object identity is part of the scene hash, not definition-content equivalence.
        return Fingerprint(copy);
    }

    public static string MemberFingerprint(RhinoObject obj) => Fingerprint(obj.Geometry) + ":" + AttributesFingerprint(obj.Attributes);
    public static string Fingerprint(CommonObject value) => Hash(value.ToJSON(Serialization));
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    public static double? Finite(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;

    private static int NakedEdges(GeometryBase geometry)
    {
        if (!geometry.IsValid) return 0;
        if (geometry is Brep brep) return brep.Edges.Count(x => x.Valence == EdgeAdjacency.Naked);
        using var converted = geometry switch { Extrusion extrusion => extrusion.ToBrep(), Surface surface => surface.ToBrep(), _ => null };
        return converted?.Edges.Count(x => x.Valence == EdgeAdjacency.Naked) ?? 0;
    }

    public static SyncRoleHints Hints(RhinoDoc document, RhinoObject obj)
    {
        var layer = document.Layers[obj.Attributes.LayerIndex]?.FullPath ?? "";
        var material = obj.GetMaterial(true)?.Name;
        string? role = null, source = null, orientation = null, orientationSource = null;
        foreach (var key in new[] { "miki:role", "role" })
        {
            var value = obj.Attributes.GetUserString(key) ?? obj.Geometry.GetUserString(key);
            if (string.IsNullOrWhiteSpace(value)) continue;
            role = Classify(value); source = "userText:" + key + "=" + value; break;
        }
        if (source is null)
        {
            role = layer.Split("::", StringSplitOptions.None).Reverse().Select(Classify).FirstOrDefault(x => x is not null);
            if (role is not null) source = "layer";
            else { role = Classify(material); if (role is not null) source = "material"; }
        }
        foreach (var key in new[] { "miki:orientation", "orientation" })
        {
            var value = obj.Attributes.GetUserString(key) ?? obj.Geometry.GetUserString(key);
            if (string.IsNullOrWhiteSpace(value)) continue;
            orientation = value.Trim(); orientationSource = "userText:" + key + "=" + value; break;
        }
        return new(role, source, layer, material, orientation, orientationSource);
    }

    private static string? Classify(string? value)
    {
        var tokens = Regex.Split(value?.ToLowerInvariant() ?? "", "[^\\p{L}\\p{Nd}]+", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (tokens.Any(x => x is "glass" or "glazing" or "glaz" or "window" or "windows")) return "glazing";
        if (tokens.Any(x => x is "wall" or "walls" or "facade" or "curtainwall")) return "wall";
        if (tokens.Any(x => x is "floor" or "floors" or "flor" or "slab" or "slabs" or "deck")) return "floor";
        return null;
    }
}
