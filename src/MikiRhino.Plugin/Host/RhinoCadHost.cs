using System.Drawing;
using System.Drawing.Imaging;
using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.DocObjects;
using Rhino.DocObjects.Tables;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>RhinoCommon access is UI-thread-only and explicitly bound to one runtime document.</summary>
public sealed class RhinoCadHost : ICadHost, IDisposable
{
    private RhinoTransactionScope? _transaction;
    private readonly DocumentMutationGuard _mutations;
    private Action? _previewInvalidated;
    private bool _monitoring;
    private bool _notifyRepeatedPreviewInvalidations;
    private bool _disposed;
    private Eto.Forms.UITimer? _selectionTimer;
    private Action<SelectionSummary>? _selectionChanged;
    private (int Units, double Absolute, double Relative, double Angular) _documentBasis;
    private readonly string _locale;
    public uint DocumentSerial { get; }
    internal bool OwnsTransaction => _transaction is not null;
    internal event Action<uint, bool>? BatchCommitted;
    public bool IsRecording => _transaction?.IsRecording == true;

    public RhinoCadHost(uint expectedSerial, string locale = "en")
    {
        DocumentSerial = expectedSerial;
        _locale = locale;
        RequireDocument(expectedSerial, locale);
        _mutations = new DocumentMutationGuard(expectedSerial, locale);
    }

    public static RhinoDoc RequireDocument(uint expectedSerial, string locale = "en")
    {
        if (RhinoApp.InvokeRequired) throw HostMessages.Error("host.uiThreadRequired", locale);
        var document = RhinoDoc.ActiveDoc;
        if (expectedSerial == 0 || document is null || document.RuntimeSerialNumber != expectedSerial)
            throw HostMessages.Error("host.documentChanged", locale);
        return document;
    }

    internal RhinoDoc BoundDocument()
    {
        if (_disposed) throw HostMessages.Error("host.mutation.disposed", _locale);
        return RequireDocument(DocumentSerial, _locale);
    }

    /// <summary>Remains active while this host retains document history or a visible diff.</summary>
    public void MonitorPreview(Action previewInvalidated)
    {
        var document = BoundDocument();
        if (_monitoring) { RequirePreviewUnchanged(); return; }
        _mutations.BeginPreview(_mutations.Revision);
        _documentBasis = Basis(document);
        _previewInvalidated = previewInvalidated;
        RhinoDoc.AddRhinoObject += ObjectChanged;
        RhinoDoc.DeleteRhinoObject += ObjectChanged;
        RhinoDoc.ReplaceRhinoObject += ObjectReplaced;
        RhinoDoc.UndeleteRhinoObject += ObjectChanged;
        RhinoDoc.ModifyObjectAttributes += AttributesChanged;
        RhinoDoc.LayerTableEvent += LayersChanged;
        RhinoDoc.MaterialTableEvent += MaterialsChanged;
        RhinoDoc.InstanceDefinitionTableEvent += DefinitionsChanged;
        RhinoDoc.DocumentPropertiesChanged += PropertiesChanged;
        _monitoring = true;
    }

    // Native MCP serializes tool approvals. Every new approval evaluates the current
    // document, rather than reusing a stale preview from an earlier request. Keep
    // monitoring after approval to reject edits racing the subsequent transaction.
    internal void MonitorMcpPreview(Action previewInvalidated)
    {
        if (!_monitoring) MonitorPreview(previewInvalidated);
        else
        {
            var document = BoundDocument();
            _mutations.BeginPreview(_mutations.Revision);
            _documentBasis = Basis(document);
            _previewInvalidated = previewInvalidated;
        }
        _notifyRepeatedPreviewInvalidations = true;
    }

    public void RequirePreviewUnchanged()
    {
        BoundDocument();
        _mutations.RequireUnchanged();
    }

    private void ObjectChanged(object? sender, RhinoObjectEventArgs args) => ObserveMutation(
        args.TheObject.Document?.RuntimeSerialNumber ?? (sender as RhinoDoc)?.RuntimeSerialNumber ?? RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0);
    private void ObjectReplaced(object? sender, RhinoReplaceObjectEventArgs args) => ObserveMutation(args.Document.RuntimeSerialNumber);
    private void AttributesChanged(object? sender, RhinoModifyObjectAttributesEventArgs args) => ObserveMutation(args.Document.RuntimeSerialNumber);
    private void LayersChanged(object? sender, LayerTableEventArgs args) => ObserveMutation(args.Document.RuntimeSerialNumber);
    private void MaterialsChanged(object? sender, MaterialTableEventArgs args) => ObserveMutation(args.Document.RuntimeSerialNumber);
    private void DefinitionsChanged(object? sender, InstanceDefinitionTableEventArgs args) => ObserveMutation(args.Document.RuntimeSerialNumber);
    private static (int, double, double, double) Basis(RhinoDoc document) => ((int)document.ModelUnitSystem,
        document.ModelAbsoluteTolerance, document.ModelRelativeTolerance, document.ModelAngleToleranceRadians);

    private void PropertiesChanged(object? sender, DocumentEventArgs args)
    {
        if (args.DocumentSerialNumber != DocumentSerial || args.Document is null) return;
        var basis = Basis(args.Document);
        if (basis == _documentBasis) return; // Viewport and unrelated document properties do not stale geometry.
        _documentBasis = basis;
        ObserveMutation(args.DocumentSerialNumber);
    }

    private void ObserveMutation(uint serial)
    {
        if (_disposed) return;
        var firstInvalidation = _mutations.ObserveMutation(serial);
        if (firstInvalidation || (_notifyRepeatedPreviewInvalidations && serial == DocumentSerial && _mutations.UnexpectedManualMutation))
            _previewInvalidated?.Invoke();
    }

    public DocumentSnapshot GetSnapshot()
    {
        var doc = BoundDocument();
        return new(DocumentSerial, doc.Name ?? string.Empty, doc.ModelUnitSystem.ToString(),
            doc.ModelAbsoluteTolerance, doc.Views.ActiveView?.ActiveViewport.Name ?? string.Empty,
            doc.Layers.Count(layer => !layer.IsDeleted), doc.Objects.GetSelectedObjects(false, false).Count());
    }

    public SelectionSummary GetSelectionSummary()
    {
        var doc = BoundDocument();
        var objects = doc.Objects.GetSelectedObjects(false, false).Where(obj => !obj.IsDeleted).OrderBy(obj => obj.Id).ToArray();
        var bounds = BoundingBox.Empty;
        foreach (var obj in objects) bounds.Union(obj.Geometry.GetBoundingBox(false));
        var scale = MetresPerUnit(doc);
        var box = bounds.IsValid && scale.HasValue ? new[] { bounds.Min.X * scale.Value, bounds.Min.Y * scale.Value, bounds.Min.Z * scale.Value,
            bounds.Max.X * scale.Value, bounds.Max.Y * scale.Value, bounds.Max.Z * scale.Value } : null;
        if (box?.Any(n => !double.IsFinite(n)) == true) box = null;
        return new(objects.Length, objects.Take(SelectionSummary.MaximumObjectIds).Select(obj => obj.Id).ToArray(), false,
            objects.GroupBy(obj => obj.Geometry.GetType().Name).ToDictionary(group => group.Key, group => group.Count()),
            objects.Select(obj => doc.Layers[obj.Attributes.LayerIndex]?.FullPath ?? string.Empty).Distinct(StringComparer.Ordinal).ToArray(), box);
    }

    internal static double? MetresPerUnit(RhinoDoc doc)
    {
        if (doc.ModelUnitSystem is UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits) return null;
        var scale = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Meters);
        return double.IsFinite(scale) && scale > 0 ? scale : null;
    }

    internal HudPoint3D? ObjectAnchorM(Guid objectId)
    {
        var doc = BoundDocument();
        var box = doc.Objects.FindId(objectId)?.Geometry.GetBoundingBox(true);
        if (box is not { IsValid: true } b || MetresPerUnit(doc) is not { } scale) return null;
        var center = b.Center;
        return double.IsFinite(center.X * scale) && double.IsFinite(center.Y * scale) && double.IsFinite(center.Z * scale)
            ? new(center.X * scale, center.Y * scale, center.Z * scale) : null;
    }

    /// <summary>Selection is view context, never a document mutation. Eto's timer fires on Rhino's UI thread.</summary>
    public void MonitorSelection(Action<SelectionSummary> changed)
    {
        BoundDocument();
        ArgumentNullException.ThrowIfNull(changed);
        _selectionChanged = changed;
        if (_selectionTimer is not null) return;
        _selectionTimer = new Eto.Forms.UITimer { Interval = 0.15 };
        _selectionTimer.Elapsed += PublishSelection;
        RhinoDoc.SelectObjects += SelectionChanged;
        RhinoDoc.DeselectObjects += SelectionChanged;
        RhinoDoc.DeselectAllObjects += SelectionCleared;
    }

    private void SelectionChanged(object? sender, RhinoObjectSelectionEventArgs args) => ScheduleSelection(args.Document?.RuntimeSerialNumber ?? 0);
    private void SelectionCleared(object? sender, RhinoDeselectAllObjectsEventArgs args) => ScheduleSelection(args.Document?.RuntimeSerialNumber ?? 0);
    private void ScheduleSelection(uint serial)
    {
        if (_disposed || serial != DocumentSerial || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != DocumentSerial) return;
        _selectionTimer?.Stop();
        _selectionTimer?.Start();
    }
    private void PublishSelection(object? sender, EventArgs args)
    {
        _selectionTimer?.Stop();
        if (_disposed || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != DocumentSerial) return;
        _selectionChanged?.Invoke(GetSelectionSummary());
    }

    public void ClearSelection()
    {
        var doc = BoundDocument();
        doc.Objects.UnselectAll();
        doc.Views.Redraw();
    }

    public void FocusSelection()
    {
        var doc = BoundDocument();
        var ids = doc.Objects.GetSelectedObjects(false, false).Select(obj => obj.Id).ToArray();
        if (ids.Length > 0) ZoomToObjects(ids);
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
        if (_transaction is not null) throw HostMessages.Error("host.transactionActive", _locale);
        var mutation = _mutations.BeginHostMutation();
        var before = _mutations.Revision;
        var scope = new RhinoTransactionScope(doc, DocumentSerial, _locale, onClosed: () =>
        {
            _transaction = null;
            mutation.Dispose();
        }, onCommitted: record => BatchCommitted?.Invoke(record, _mutations.Revision != before));
        try
        {
            _transaction = scope;
            scope.Begin(description);
            return scope;
        }
        catch { scope.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_transaction is not null) throw HostMessages.Error("host.transactionActive", _locale);
        if (_selectionTimer is not null)
        {
            RhinoDoc.SelectObjects -= SelectionChanged;
            RhinoDoc.DeselectObjects -= SelectionChanged;
            RhinoDoc.DeselectAllObjects -= SelectionCleared;
            _selectionTimer.Stop();
            _selectionTimer.Elapsed -= PublishSelection;
            _selectionTimer.Dispose();
            _selectionTimer = null;
            _selectionChanged = null;
        }
        if (_monitoring)
        {
            RhinoDoc.AddRhinoObject -= ObjectChanged;
            RhinoDoc.DeleteRhinoObject -= ObjectChanged;
            RhinoDoc.ReplaceRhinoObject -= ObjectReplaced;
            RhinoDoc.UndeleteRhinoObject -= ObjectChanged;
            RhinoDoc.ModifyObjectAttributes -= AttributesChanged;
            RhinoDoc.LayerTableEvent -= LayersChanged;
            RhinoDoc.MaterialTableEvent -= MaterialsChanged;
            RhinoDoc.InstanceDefinitionTableEvent -= DefinitionsChanged;
            RhinoDoc.DocumentPropertiesChanged -= PropertiesChanged;
        }
        _disposed = true;
        _monitoring = false;
        _previewInvalidated = null;
        _mutations.Dispose();
    }
}
