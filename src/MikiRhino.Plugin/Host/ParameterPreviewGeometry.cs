using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed record ParameterPreviewSnapshot(IReadOnlyDictionary<Guid, string> Objects, bool Modified);

/// <summary>Owns evaluated geometry until rollback is verified and the display conduit clones it.</summary>
internal sealed class ParameterPreviewGeometry(string locale) : IDisposable
{
    internal const int MaximumItems = 10000;
    private readonly List<PreviewItem> _items = [];
    internal int Count => _items.Count;

    internal void Add(Guid id, PreviewKind kind, GeometryBase source)
    {
        if (_items.Count >= MaximumItems || !source.IsValid) throw HostMessages.Error("host.previewGeometry", locale);
        var copy = source.Duplicate();
        if (copy is null || !copy.IsValid) { copy?.Dispose(); throw HostMessages.Error("host.previewGeometry", locale); }
        _items.Add(new(id, kind, copy));
    }

    internal BoundingBox EvaluatedBounds()
    {
        var bounds = BoundingBox.Empty;
        foreach (var item in _items)
            if (item.Kind != PreviewKind.Delete) bounds.Union(((GeometryBase)item.Geometry!).GetBoundingBox(true));
        return bounds;
    }

    internal void Publish(RhinoPreviewConduit conduit) => conduit.SetPreview(_items);

    internal static ParameterPreviewSnapshot Snapshot(RhinoDoc document) =>
        new(RhinoCadHost.Objects(document).ToDictionary(obj => obj.Id, SyncSceneSnapshot.MemberFingerprint), document.Modified);

    internal static void VerifyRestored(RhinoDoc document, ParameterPreviewSnapshot before, string locale)
    {
        var restored = Snapshot(document).Objects;
        if (before.Objects.Count != restored.Count || before.Objects.Any(item => !restored.TryGetValue(item.Key, out var value) || value != item.Value))
            throw HostMessages.Error("host.undoCleanupFailed", locale);
        // The whole preview/rollback is synchronous; only restore the dirty flag after verifying native object restoration.
        document.Modified = before.Modified;
    }

    public void Dispose()
    {
        foreach (var item in _items) ((GeometryBase)item.Geometry!).Dispose();
        _items.Clear();
    }
}
