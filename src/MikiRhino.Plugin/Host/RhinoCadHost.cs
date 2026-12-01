using System.Drawing;
using System.Drawing.Imaging;
using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>RhinoCommon access is UI-thread-only and explicitly bound to one runtime document.</summary>
public sealed class RhinoCadHost : ICadHost
{
    private RhinoTransactionScope? _turn;
    private readonly string _locale;
    public uint DocumentSerial { get; }
    public bool IsRecording => _turn?.IsRecording == true;

    public RhinoCadHost(uint expectedSerial, string locale = "en")
    {
        DocumentSerial = expectedSerial;
        _locale = locale;
        RequireDocument(expectedSerial, locale);
    }

    public static RhinoDoc RequireDocument(uint expectedSerial, string locale = "en")
    {
        if (RhinoApp.InvokeRequired) throw HostMessages.Error("host.uiThreadRequired", locale);
        var document = RhinoDoc.ActiveDoc;
        if (expectedSerial == 0 || document is null || document.RuntimeSerialNumber != expectedSerial)
            throw HostMessages.Error("host.documentChanged", locale);
        return document;
    }

    internal RhinoDoc BoundDocument() => RequireDocument(DocumentSerial, _locale);

    public DocumentSnapshot GetSnapshot()
    {
        var doc = BoundDocument();
        return new(DocumentSerial, doc.Name ?? string.Empty, doc.ModelUnitSystem.ToString(),
            doc.ModelAbsoluteTolerance, doc.Views.ActiveView?.ActiveViewport.Name ?? string.Empty,
            doc.Layers.Count(layer => !layer.IsDeleted), doc.Objects.GetSelectedObjects(false, false).Count());
    }

    public IReadOnlyList<CadLayer> ListLayers()
    {
        var doc = BoundDocument();
        return doc.Layers.Where(layer => !layer.IsDeleted).OrderBy(layer => layer.Index)
            .Select(layer => new CadLayer(layer.Id, layer.Name, layer.FullPath, layer.ParentLayerId,
                layer.IsVisible, layer.IsLocked)).ToArray();
    }

    public IReadOnlyList<CadObjectSummary> ListObjects(bool selectedOnly = false)
    {
        var doc = BoundDocument();
        return Objects(doc, selectedOnly).OrderBy(obj => obj.Id).Select(obj => new CadObjectSummary(
            obj.Id, obj.Attributes.Name ?? string.Empty, obj.Geometry.GetType().Name,
            doc.Layers[obj.Attributes.LayerIndex]?.Id ?? Guid.Empty, obj.IsSelected(false) != 0,
            ToBounds(obj.Geometry.GetBoundingBox(true)))).ToArray();
    }

    internal static IEnumerable<RhinoObject> Objects(RhinoDoc doc, bool selectedOnly = false) =>
        selectedOnly ? doc.Objects.GetSelectedObjects(false, false) : doc.Objects.GetObjectList(new ObjectEnumeratorSettings
        {
            NormalObjects = true, LockedObjects = true, HiddenObjects = true,
            ReferenceObjects = true, IncludeLights = false, IncludeGrips = false
        });

    internal RhinoObject FindObject(Guid id)
    {
        var obj = BoundDocument().Objects.FindId(id);
        if (id == Guid.Empty || obj is null || obj.IsDeleted) throw HostMessages.Error("host.objectMissing", _locale);
        return obj;
    }

    public GeometryInspection InspectGeometry(Guid objectId)
    {
        var doc = BoundDocument();
        var geometry = FindObject(objectId).Geometry;
        bool? closed = null, solid = null;
        double? length = null, area = null, volume = null;
        switch (geometry)
        {
            case Curve curve:
                closed = curve.IsClosed;
                if (curve.IsValid) length = Finite(curve.GetLength());
                if (curve.IsValid && curve.IsClosed && curve.IsPlanar(doc.ModelAbsoluteTolerance))
                {
                    using var properties = AreaMassProperties.Compute(curve);
                    area = Finite(properties?.Area);
                }
                break;
            case Brep brep:
                closed = solid = brep.IsSolid;
                MeasureBrep(brep, out area, out volume);
                break;
            case Extrusion extrusion:
                closed = solid = extrusion.IsSolid;
                using (var converted = extrusion.ToBrep()) MeasureBrep(converted, out area, out volume);
                break;
            case Surface surface:
                closed = surface.IsClosed(0) || surface.IsClosed(1);
                using (var converted = surface.ToBrep()) MeasureBrep(converted, out area, out volume);
                break;
            case Mesh mesh:
                closed = mesh.IsClosed;
                solid = mesh.IsClosed && mesh.IsManifold(true, out _, out _);
                if (mesh.IsValid)
                {
                    using var ap = AreaMassProperties.Compute(mesh);
                    area = Finite(ap?.Area);
                    if (solid == true)
                    {
                        using var vp = VolumeMassProperties.Compute(mesh);
                        volume = Finite(vp?.Volume);
                    }
                }
                break;
        }
        return new(objectId, geometry.GetType().Name, geometry.IsValid, closed, solid,
            length, area, volume, ToBounds(geometry.GetBoundingBox(true)), doc.ModelUnitSystem.ToString(),
            doc.ModelAbsoluteTolerance);
    }

    private static void MeasureBrep(Brep? brep, out double? area, out double? volume)
    {
        area = volume = null;
        if (brep?.IsValid != true) return;
        using var ap = AreaMassProperties.Compute(brep);
        area = Finite(ap?.Area);
        if (!brep.IsSolid) return;
        using var vp = VolumeMassProperties.Compute(brep);
        volume = Finite(vp?.Volume);
    }

    private static double? Finite(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;
    internal static CadBoundingBox? ToBounds(BoundingBox box) => box.IsValid
        ? new(new(box.Min.X, box.Min.Y, box.Min.Z), new(box.Max.X, box.Max.Y, box.Max.Z)) : null;

    public void SelectObjects(IReadOnlyList<Guid> objectIds)
    {
        var doc = BoundDocument();
        foreach (var id in objectIds) _ = FindObject(id);
        if (doc.Objects.Select(objectIds.Distinct()) != objectIds.Distinct().Count())
            throw HostMessages.Error("host.selectionFailed", _locale);
        doc.Views.Redraw();
    }

    public void ZoomToObjects(IReadOnlyList<Guid> objectIds)
    {
        var doc = BoundDocument();
        var box = BoundingBox.Empty;
        foreach (var id in objectIds) box.Union(FindObject(id).Geometry.GetBoundingBox(true));
        var view = doc.Views.ActiveView;
        if (!box.IsValid || view is null || !view.ActiveViewport.ZoomBoundingBox(box))
            throw HostMessages.Error("host.viewportUnavailable", _locale);
        view.Redraw();
    }

    public string CaptureViewportBase64(int width = 1280, int height = 720)
    {
        var doc = BoundDocument();
        if (width is < 64 or > 4096 || height is < 64 or > 4096)
            throw HostMessages.Error("host.invalidArguments", _locale);
        var view = doc.Views.ActiveView ?? throw HostMessages.Error("host.viewportUnavailable", _locale);
        using var bitmap = view.CaptureToBitmap(new Size(width, height))
            ?? throw HostMessages.Error("host.captureFailed", _locale);
        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        if (output.Length > 8 * 1024 * 1024) throw HostMessages.Error("host.captureFailed", _locale);
        return Convert.ToBase64String(output.GetBuffer(), 0, checked((int)output.Length));
    }

    public ITransactionScope BeginTransaction(string description)
    {
        var doc = BoundDocument();
        if (_turn is not null) return _turn.BeginNested(description);
        var scope = new RhinoTransactionScope(doc, DocumentSerial, _locale);
        scope.Begin(description);
        return scope;
    }

    /// <summary>The caller must isolate user document editing with an owned modal UI until this scope is disposed.</summary>
    public RhinoTransactionScope BeginModelingTurn(string? description = null)
    {
        var doc = BoundDocument();
        if (_turn is not null) throw HostMessages.Error("host.turnActive", _locale);
        var scope = new RhinoTransactionScope(doc, DocumentSerial, _locale, lazy: true, onClosed: () => _turn = null);
        scope.Begin(description ?? HostMessages.Text("host.transactionTitle", _locale));
        _turn = scope;
        return scope;
    }
}
