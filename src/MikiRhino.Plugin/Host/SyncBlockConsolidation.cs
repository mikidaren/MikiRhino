using Rhino;
using Rhino.DocObjects;
using Rhino.DocObjects.Custom;
using Rhino.Geometry;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Plugin.Host;

internal static class SyncBlockConsolidation
{
    public static void Validate(RhinoDoc doc, IReadOnlyList<BlockConsolidation> operations, string locale)
    {
        foreach (var operation in operations)
        {
            var source = Definition(doc, operation.SourceDefinitionId, locale);
            var target = Definition(doc, operation.TargetDefinitionId, locale);
            if (!SyncSceneSnapshot.IsEditable(source) || !SyncSceneSnapshot.IsEditable(target)) Fail(locale);
            var left = source.GetObjects().OrderBy(SyncSceneSnapshot.MemberFingerprint, StringComparer.Ordinal).ToArray();
            var right = target.GetObjects().OrderBy(SyncSceneSnapshot.MemberFingerprint, StringComparer.Ordinal).ToArray();
            if (left.Length != right.Length || left.Length == 0) Fail(locale);
            for (var index = 0; index < left.Length; index++)
                if (SyncSceneSnapshot.MemberFingerprint(left[index]) != SyncSceneSnapshot.MemberFingerprint(right[index]) ||
                    !GeometryBase.GeometryEquals(left[index].Geometry, right[index].Geometry)) Fail(locale);
        }
    }

    /// <summary>Called only inside the host transaction. Every retained direct and nested reference is verified before deleting a definition.</summary>
    public static void Apply(RhinoDoc doc, IReadOnlyList<BlockConsolidation> operations, string locale, CancellationToken token)
    {
        if (operations.Count == 0) return;
        var map = operations.ToDictionary(x => x.SourceDefinitionId, x => x.TargetDefinitionId);
        var preservedInstances = RhinoCadHost.Objects(doc).OfType<InstanceObject>().Select(x => new
        {
            x.Id, Transform = x.InstanceXform, Definition = map.GetValueOrDefault(x.InstanceDefinition.Id, x.InstanceDefinition.Id),
            Attributes = SyncSceneSnapshot.AttributesFingerprint(x.Attributes)
        }).ToArray();
        foreach (var instance in RhinoCadHost.Objects(doc).OfType<InstanceObject>().Where(x => map.ContainsKey(x.InstanceDefinition.Id)).ToArray())
        {
            token.ThrowIfCancellationRequested();
            var id = instance.Id;
            var transform = instance.InstanceXform;
            var attributes = SyncSceneSnapshot.AttributesFingerprint(instance.Attributes);
            var target = Definition(doc, map[instance.InstanceDefinition.Id], locale);
            if (!doc.Objects.ReplaceInstanceObject(id, target.Index)) Fail(locale);
            if (doc.Objects.FindId(id) is not InstanceObject readback || readback.InstanceDefinition.Id != target.Id ||
                readback.InstanceXform != transform || SyncSceneSnapshot.AttributesFingerprint(readback.Attributes) != attributes) Fail(locale);
        }
        foreach (var definition in doc.InstanceDefinitions.Where(x => !x.IsDeleted && !map.ContainsKey(x.Id)).OrderBy(x => x.Id).ToArray())
        {
            token.ThrowIfCancellationRequested();
            var members = definition.GetObjects();
            if (!members.Any(x => x.Geometry is InstanceReferenceGeometry reference && map.ContainsKey(reference.ParentIdefId))) continue;
            if (!SyncSceneSnapshot.IsEditable(definition)) Fail(locale);
            var geometry = new List<GeometryBase>();
            var attributes = new List<ObjectAttributes>();
            try
            {
                foreach (var member in members)
                {
                    GeometryBase copy;
                    if (member.Geometry is InstanceReferenceGeometry reference && map.TryGetValue(reference.ParentIdefId, out var target))
                    {
                        var replacement = new InstanceReferenceGeometry(target, reference.Xform);
                        UserData.Copy(reference, replacement);
                        if (reference.UserData.Count != replacement.UserData.Count) { replacement.Dispose(); Fail(locale); }
                        copy = replacement;
                    }
                    else copy = member.Geometry.Duplicate();
                    geometry.Add(copy);
                    attributes.Add(member.Attributes.Duplicate());
                }
                var expected = geometry.Zip(attributes, (g, a) => SyncSceneSnapshot.Fingerprint(g) + ":" + SyncSceneSnapshot.AttributesFingerprint(a))
                    .Order(StringComparer.Ordinal).ToArray();
                if (!doc.InstanceDefinitions.ModifyGeometry(definition.Index, geometry, attributes)) Fail(locale);
                var actual = Definition(doc, definition.Id, locale).GetObjects().Select(SyncSceneSnapshot.MemberFingerprint).Order(StringComparer.Ordinal).ToArray();
                if (!expected.SequenceEqual(actual, StringComparer.Ordinal)) Fail(locale);
            }
            finally
            {
                foreach (var value in geometry) value.Dispose();
                foreach (var value in attributes) value.Dispose();
            }
        }
        foreach (var expected in preservedInstances)
            if (doc.Objects.FindId(expected.Id) is not InstanceObject actual || actual.InstanceDefinition.Id != expected.Definition ||
                actual.InstanceXform != expected.Transform || SyncSceneSnapshot.AttributesFingerprint(actual.Attributes) != expected.Attributes) Fail(locale);
        // Sources can reference other sources. Delete only unreferenced definitions, parents before children.
        var pending = map.Keys.ToHashSet();
        while (pending.Count != 0)
        {
            token.ThrowIfCancellationRequested();
            var removed = false;
            foreach (var id in pending.Order().ToArray())
            {
                var definition = Definition(doc, id, locale);
                if (definition.GetReferences(1).Length != 0 || definition.GetReferences(2).Length != 0) continue;
                // Delete retains Undo information; permanent Purge would defeat atomic rollback.
                if (!doc.InstanceDefinitions.Delete(definition.Index, deleteReferences: false, quiet: true)) Fail(locale);
                if (doc.InstanceDefinitions.FindId(id) is { IsDeleted: false }) Fail(locale);
                pending.Remove(id); removed = true;
            }
            if (!removed) Fail(locale);
        }
    }

    private static InstanceDefinition Definition(RhinoDoc doc, Guid id, string locale) =>
        doc.InstanceDefinitions.FindId(id) is { IsDeleted: false } definition ? definition : throw HostMessages.Error("sync.applyFailed", locale);
    private static void Fail(string locale) => throw HostMessages.Error("sync.applyFailed", locale);
}
