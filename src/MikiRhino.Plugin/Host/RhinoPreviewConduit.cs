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
    private readonly Guid _heatmapId = Guid.NewGuid();
    private bool _disposed;
    internal void SetHeatmap(Mesh markers, IEnumerable<HudCallout> extrema)
    {
        SetPreview([new PreviewItem(_heatmapId, PreviewKind.Highlight, markers)]);
        SetCallouts(extrema);
    }
    public IReadOnlyList<PreviewItem> Items => _state.Items;
    internal long GeometryRevision => _state.GeometryRevision;
    public IReadOnlyList<HudCallout> Callouts => _state.Callouts;
    public string? Banner => _state.Banner;

    internal BoundingBox GetPreviewBounds()
    {
        RhinoCadHost.RequireDocument(expectedSerial, locale);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var bounds = BoundingBox.Unset;
        foreach (var (_, geometry) in _geometry)
            if (geometry.IsValid) bounds.Union(geometry.GetBoundingBox(true));
        return bounds;
    }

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
        if (_geometry.Any(row => row.Item.ObjectId == _heatmapId) && !copies.Any(row => row.Item.ObjectId == _heatmapId))
            _state.SetCallouts([]);
        _geometry = copies;
        _state.SetPreview(copies.Select(row => row.Item));
        _state.SetBanner(copies.Any(row => row.Item.Kind != PreviewKind.Highlight)
            ? DiagnosticHudProjection.Text("preview", locale, Items.Count(item => item.Kind == PreviewKind.Add),
                Items.Count(item => item.Kind == PreviewKind.Modify), Items.Count(item => item.Kind == PreviewKind.Delete)) : null);
        UpdateEnabled();
        doc.Views.Redraw();
    }

    public void SetCallouts(IEnumerable<HudCallout> callouts)
    {
        var doc = RhinoCadHost.RequireDocument(expectedSerial, locale);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _state.SetCallouts(callouts);
        UpdateEnabled();
        doc.Views.Redraw();
    }

    public void SetBanner(string? banner)
    {
        var doc = RhinoCadHost.RequireDocument(expectedSerial, locale);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _state.SetBanner(banner);
        UpdateEnabled();
        doc.Views.Redraw();
    }

    private void UpdateEnabled() => Enabled = Items.Count != 0 || Callouts.Count != 0 || Banner is not null;

    public void Highlight(Guid objectId) => HighlightObjects([objectId]);

    public void HighlightObjects(IEnumerable<Guid> objectIds)
    {
        RhinoCadHost.RequireDocument(expectedSerial, locale);
        var candidate = new PreviewState();
        candidate.SetPreview(_geometry.Select(row => row.Item with { Geometry = row.Geometry }));
        candidate.SetPreview(candidate.Items.Where(item => item.Kind != PreviewKind.Highlight)
            .Concat(objectIds.Select(id => new PreviewItem(id, PreviewKind.Highlight))));
        var banner = Banner;
        SetPreview(candidate.Items);
        SetBanner(banner);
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

    protected override void DrawForeground(DrawEventArgs e)
    {
        if (_disposed || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != expectedSerial || e.RhinoDoc?.RuntimeSerialNumber != expectedSerial) return;
        var size = e.Viewport.Size;
        if (size.Width < 48 || size.Height < 48) return;
        var occupied = new List<Rectangle>();
        if (Banner is { } banner) occupied.Add(DrawPill(e, banner, new Point2d(14, 30), Color.FromArgb(71, 85, 105), size.Width));
        if (RhinoCadHost.MetresPerUnit(e.RhinoDoc) is not { } metresPerUnit) return;
        var visible = 0;
        foreach (var callout in Callouts)
        {
            if (visible >= PreviewState.MaximumVisibleCallouts) break;
            var world = new Point3d(callout.AnchorM.X / metresPerUnit, callout.AnchorM.Y / metresPerUnit, callout.AnchorM.Z / metresPerUnit);
            if (!world.IsValid || !e.Viewport.IsVisible(world)) continue;
            var screen = e.Viewport.WorldToClient(world);
            if (!double.IsFinite(screen.X) || !double.IsFinite(screen.Y)) continue;
            var color = callout.Severity switch
            {
                HudSeverity.Warning => Color.FromArgb(180, 83, 9), HudSeverity.Error => Color.FromArgb(185, 28, 28),
                HudSeverity.Success => Color.FromArgb(21, 128, 61), _ => Color.FromArgb(3, 105, 161)
            };
            var text = FitLabel(e, callout.Label, size.Width - 36);
            var measure = e.Display.Measure2dText(text, Point2d.Origin, false, 0, 13, "Arial");
            var width = measure.Width + 16;
            var x = Math.Clamp((int)screen.X + 12, 8, Math.Max(8, size.Width - width - 8));
            var y = Math.Clamp((int)screen.Y - 10, 30, size.Height - 12);
            var pill = new Rectangle(x - 8, y - 19, width, 27);
            for (var attempt = 0; attempt < 4 && occupied.Any(rect => rect.IntersectsWith(pill)); attempt++) { y += 30; pill.Y += 30; }
            if (pill.Bottom >= size.Height || occupied.Any(rect => rect.IntersectsWith(pill))) continue;
            e.Display.Draw2dLine(new PointF((float)screen.X, (float)screen.Y), new PointF(x, y - 5), color, 1);
            e.Display.DrawRoundedRectangle(new PointF((float)screen.X, (float)screen.Y), 6, 6, 3, color, 1, color);
            occupied.Add(DrawPill(e, text, new Point2d(x, y), color, size.Width));
            visible++;
        }
    }

    private static string FitLabel(DrawEventArgs e, string label, int width)
    {
        while (label.Length > 1 && e.Display.Measure2dText(label, Point2d.Origin, false, 0, 13, "Arial").Width > width)
            label = SelectionSummary.CleanLabel(label, label.Length - 1);
        return label;
    }

    private static Rectangle DrawPill(DrawEventArgs e, string text, Point2d point, Color color, int viewportWidth)
    {
        text = FitLabel(e, text, viewportWidth - 36);
        var measured = e.Display.Measure2dText(text, Point2d.Origin, false, 0, 13, "Arial");
        var rect = new Rectangle((int)point.X - 8, (int)point.Y - 19, measured.Width + 16, 27);
        e.Display.DrawRoundedRectangle(new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f), rect.Width, rect.Height, 6, color, 1, color);
        e.Display.Draw2dText(text, Color.White, point, false, 13, "Arial");
        return rect;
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
                case Mesh mesh when item.ObjectId == _heatmapId: e.Display.DrawMeshFalseColors(mesh); break;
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
