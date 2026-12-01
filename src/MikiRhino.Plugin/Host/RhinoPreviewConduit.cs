using System.Drawing;
using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.Display;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Transient overlays own geometry copies, never document geometry or the caller's preview inputs.</summary>
public sealed class RhinoPreviewConduit(uint expectedSerial, string locale = "en") : DisplayConduit, IPreviewConduit, IDisposable
{
    private readonly PreviewState _state = new();
    private List<(PreviewItem Item, GeometryBase Geometry)> _geometry = [];
    private readonly Dictionary<Guid, GeometryBase> _deleted = [];
    private bool _disposed;
    public IReadOnlyList<PreviewItem> Items => _state.Items;

    public void SetPreview(IEnumerable<PreviewItem> items)
    {
        var doc = RhinoCadHost.RequireDocument(expectedSerial, locale);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var candidate = new PreviewState();
        candidate.SetPreview(items);
        var copies = new List<(PreviewItem Item, GeometryBase Geometry)>();
        try
        {
            foreach (var item in candidate.Items)
            {
                var source = item.Geometry as GeometryBase ?? doc.Objects.FindId(item.ObjectId)?.Geometry
                    ?? _deleted.GetValueOrDefault(item.ObjectId);
                if (source is null || !source.IsValid) throw HostMessages.Error("host.previewGeometry", locale);
                copies.Add((item with { Geometry = null }, source.Duplicate()));
            }
        }
        catch
        {
            foreach (var (_, geometry) in copies) geometry.Dispose();
            throw;
        }
        foreach (var (_, geometry) in _geometry) geometry.Dispose();
        _geometry = copies;
        _state.SetPreview(copies.Select(row => row.Item));
        Enabled = copies.Count != 0;
        doc.Views.Redraw();
    }

    public void Highlight(Guid objectId) => HighlightObjects([objectId]);

    public void HighlightObjects(IEnumerable<Guid> objectIds)
    {
        RhinoCadHost.RequireDocument(expectedSerial, locale);
        var candidate = new PreviewState();
        candidate.SetPreview(_geometry.Select(row => row.Item with { Geometry = row.Geometry }));
        candidate.SetPreview(candidate.Items.Where(item => item.Kind != PreviewKind.Highlight)
            .Concat(objectIds.Select(id => new PreviewItem(id, PreviewKind.Highlight))));
        SetPreview(candidate.Items);
    }

    internal void RememberDeleted(Guid id, GeometryBase geometry)
    {
        RhinoCadHost.RequireDocument(expectedSerial, locale);
        var copy = geometry.Duplicate();
        if (_deleted.Remove(id, out var previous)) previous.Dispose();
        _deleted[id] = copy;
    }

    public void ResetDiff()
    {
        Clear();
        foreach (var geometry in _deleted.Values) geometry.Dispose();
        _deleted.Clear();
    }

    public void Clear()
    {
        var doc = RhinoCadHost.RequireDocument(expectedSerial, locale);
        ReleaseGeometry();
        doc.Views.Redraw();
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (RhinoApp.InvokeRequired) throw HostMessages.Error("host.uiThreadRequired", locale);
        ReleaseGeometry();
        foreach (var geometry in _deleted.Values) geometry.Dispose();
        _deleted.Clear();
        _disposed = true;
        // Disposal only releases our copies; no document access is needed after a document switch/closure.
    }

    private void ReleaseGeometry()
    {
        Enabled = false;
        _state.Clear();
        foreach (var (_, geometry) in _geometry) geometry.Dispose();
        _geometry.Clear();
    }

    protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
    {
        if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != expectedSerial ||
            e.RhinoDoc?.RuntimeSerialNumber != expectedSerial) return;
        foreach (var (_, geometry) in _geometry) e.IncludeBoundingBox(geometry.GetBoundingBox(true));
    }

    protected override void PostDrawObjects(DrawEventArgs e)
    {
        if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != expectedSerial ||
            e.RhinoDoc?.RuntimeSerialNumber != expectedSerial) return;
        foreach (var (item, geometry) in _geometry)
        {
            var color = item.Kind switch
            {
                PreviewKind.Add => Color.FromArgb(34, 197, 94),
                PreviewKind.Modify => Color.FromArgb(245, 158, 11),
                PreviewKind.Delete => Color.FromArgb(239, 68, 68),
                _ => Color.FromArgb(56, 189, 248)
            };
            switch (geometry)
            {
                case Brep brep: e.Display.DrawBrepWires(brep, color, 3); break;
                case Extrusion extrusion: e.Display.DrawExtrusionWires(extrusion, color, 3); break;
                case Curve curve: e.Display.DrawCurve(curve, color, 3); break;
                case Mesh mesh: e.Display.DrawMeshWires(mesh, color, 3); break;
                case TextDot dot: e.Display.DrawDot(dot, color, Color.White, color); break;
                case Rhino.Geometry.Point point: e.Display.DrawPoint(point.Location, PointStyle.RoundControlPoint, 6, color); break;
                case Surface surface:
                    using (var brep = surface.ToBrep()) e.Display.DrawBrepWires(brep, color, 3);
                    break;
                default: e.Display.DrawBox(geometry.GetBoundingBox(true), color, 3); break;
            }
        }
    }
}
