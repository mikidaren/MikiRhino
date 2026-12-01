using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Native drawing operations. Every document access rechecks the original active-document binding.</summary>
public sealed partial class DrawingToolsAdapter(RhinoCadHost host, string locale = "en")
{
    private const string ScaleTag = "MikiRhino.Drawing.ScaleDenominator";
    private const string ViewTag = "MikiRhino.Drawing.View";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly List<Guid> _created = [];
    private readonly HashSet<Guid> _modified = [];
    private RhinoDoc Document => host.BoundDocument();

    public ToolCallResult Invoke(string name, JsonElement args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = Document;
        _created.Clear();
        _modified.Clear();
        var payload = name switch
        {
            "drawing_add_dimensions" => AddDimensions(args, cancellationToken),
            "drawing_create_section" or "drawing_create_section_cut" => CreateSection(args, cancellationToken),
            "drawing_generate_make2d" => GenerateMake2D(args, cancellationToken),
            "drawing_create_layout" or "drawing_compose_layout" => ComposeLayout(args, cancellationToken),
            "drawing_export_pdf" => ExportPdf(args, cancellationToken),
            _ => throw HostMessages.Error("host.invalidArguments", locale)
        };
        return new(true, JsonSerializer.Serialize(payload, JsonOptions), CreatedIds: _created.ToArray(), ModifiedIds: _modified.ToArray());
    }

    private object CreateSection(JsonElement args, CancellationToken token)
    {
        var name = LineStyleTable.ValidateViewName(args.GetProperty("name").GetString()!);
        var orientation = args.GetProperty("plane").GetString();
        var horizontal = orientation == "xy";
        Check(args.TryGetProperty(horizontal ? "elevationM" : "offsetM", out var position) &&
            !args.TryGetProperty(horizontal ? "offsetM" : "elevationM", out _), "host.invalidArguments");
        Check(!RhinoCadHost.Objects(Document).OfType<ClippingPlaneObject>().Any(o => string.Equals(o.Attributes.Name, name, StringComparison.OrdinalIgnoreCase)), "drawing.nameExists");
        var factor = UnitFactor(UnitSystem.Meters, Document.ModelUnitSystem);
        var basis = SectionCutPlane.Create(orientation!, args.GetProperty("direction").GetString()!, position.GetDouble(), factor);
        var plane = new Plane(new Point3d(basis.Origin.X, basis.Origin.Y, basis.Origin.Z),
            new Vector3d(basis.XAxis.X, basis.XAxis.Y, basis.XAxis.Z), new Vector3d(basis.YAxis.X, basis.YAxis.Y, basis.YAxis.Z));
        var width = args.GetProperty("widthM").GetDouble() * factor;
        var height = args.GetProperty("heightM").GetDouble() * factor;
        Check(width > Document.ModelAbsoluteTolerance && height > Document.ModelAbsoluteTolerance, "drawing.invalidExtent");
        var viewport = Document.Views.ActiveView?.ActiveViewport ?? throw DrawingI18n.Error("drawing.viewMissing", locale);
        Check(Document.Views.ActiveView is not RhinoPageView || !((RhinoPageView)Document.Views.ActiveView).PageIsActive, "drawing.viewMissing");
        using var transaction = host.BeginTransaction(DrawingI18n.Text("drawing.transaction", locale));
        using var attributes = new ObjectAttributes { Name = name, LayerIndex = Document.Layers.CurrentLayerIndex };
        Check(attributes.SetUserString("MikiRhino.Drawing.Section", orientation));
        var includePoche = args.TryGetProperty("includePoche", out var enabled) && enabled.GetBoolean();
        var pattern = args.TryGetProperty("pochePattern", out var patternArg) ? patternArg.GetString()! : "Solid";
        var hatchIds = new List<Guid>();
        if (includePoche)
        {
            var sources = args.TryGetProperty("objectIds", out _) ? Ids(args, "objectIds") :
                RhinoCadHost.Objects(Document).Where(o => o.Visible && o.Attributes.Space == ActiveSpace.ModelSpace &&
                    (o.Geometry is Brep { IsSolid: true } or Extrusion { IsSolid: true } || o is InstanceObject))
                    .Select(o => o.Id).Take(257).ToArray();
            Check(sources.Length is > 0 and <= 256, "drawing.geometryMissing");
            Check(attributes.SetUserString("MikiRhino.Drawing.Poche", pattern));
            var denominator = args.TryGetProperty("scaleDenominator", out var scaleArg) ? scaleArg.GetInt32() : 1;
            Check(attributes.SetUserString(ScaleTag, denominator.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            hatchIds.AddRange(SectionHatches(sources, plane, plane, Transform.Identity, pattern, denominator, null, token));
        }
        var id = Document.Objects.AddClippingPlane(plane, width, height, [viewport.Id], attributes);
        Check(id != Guid.Empty);
        var created = host.FindObject(id) as ClippingPlaneObject;
        Check(created is not null && created.ClippingPlaneGeometry.Plane.IsValid && created.Attributes.Name == name);
        token.ThrowIfCancellationRequested();
        _ = Document;
        var payload = new { clippingPlaneId = id, hatchIds, name, plane = orientation, positionM = position.GetDouble(),
            direction = args.GetProperty("direction").GetString(), units = Document.ModelUnitSystem.ToString(),
            origin = new[] { plane.OriginX, plane.OriginY, plane.OriginZ }, normal = new[] { plane.Normal.X, plane.Normal.Y, plane.Normal.Z } };
        _created.AddRange(hatchIds);
        _created.Add(id);
        transaction.Complete();
        return payload;
    }

    private object GenerateMake2D(JsonElement args, CancellationToken token)
    {
        var name = LineStyleTable.ValidateViewName(args.GetProperty("viewName").GetString()!);
        Check(Document.Layers.FindByFullPath($"Drawing::{name}", -1) < 0, "drawing.nameExists");
        var ids = Ids(args, "objectIds");
        var sources = ids.Select(host.FindObject).ToArray();
        Check(sources.All(o => o.Visible && o.Attributes.Space == ActiveSpace.ModelSpace), "drawing.geometryMissing");
        var geometry = sources.SelectMany(o => Expand(o, Transform.Identity, o.Id, new HashSet<Guid>(), token)).ToArray();
        var bounds = BoundingBox.Empty;
        foreach (var item in geometry) bounds.Union(item.Geometry.GetBoundingBox(item.Transform));
        Check(bounds.IsValid, "drawing.geometryMissing");
        using var viewport = DrawingViewport(args, bounds, out var clips);
        var pocheId = DrawingProductionPolicy.PochePlane(clips.Keys, id =>
            host.FindObject(id).Attributes.GetUserString("MikiRhino.Drawing.Poche") is not null);
        var parameters = new HiddenLineDrawingParameters
        {
            AbsoluteTolerance = Document.ModelAbsoluteTolerance, Flatten = true,
            IncludeHiddenCurves = !args.TryGetProperty("includeHidden", out var hidden) || hidden.GetBoolean(),
            IncludeTangentEdges = false, IncludeTangentSeams = false, OccludingSectionOption = true
        };
        parameters.SetViewport(viewport);
        foreach (var plane in clips.Values) parameters.AddClippingPlane(plane);
        foreach (var item in geometry)
        {
            token.ThrowIfCancellationRequested();
            Check(parameters.AddGeometry(item.Geometry, item.Transform, item.SourceId, occluding_sections: true), "drawing.geometryMissing");
        }
        using var drawing = HiddenLineDrawing.Compute(parameters, true, null, token);
        token.ThrowIfCancellationRequested();
        Check(drawing is not null);
        var curves = new List<(Curve Curve, LineWeightPreset Role)>();
        try
        {
            foreach (var segment in drawing!.Segments)
            {
                token.ThrowIfCancellationRequested();
                var visibility = segment.SegmentVisibility;
                if (visibility is not (HiddenLineDrawingSegment.Visibility.Visible or HiddenLineDrawingSegment.Visibility.Hidden)) continue;
                var curve = segment.CurveGeometry?.DuplicateCurve();
                if (curve?.IsValid != true) { curve?.Dispose(); throw DrawingI18n.Error("drawing.nativeFailed", locale); }
                var role = visibility == HiddenLineDrawingSegment.Visibility.Hidden ? LineWeightPreset.Hidden
                    : segment.ParentCurve.SilhouetteType == SilhouetteType.SectionCut ? LineWeightPreset.Cut
                    : segment.IsSceneSilhouette ? LineWeightPreset.Silhouette : LineWeightPreset.Visible;
                curves.Add((curve!, role));
            }
            Check(curves.Count > 0, "drawing.noCurves");
            var outputBounds = BoundingBox.Empty;
            foreach (var item in curves) outputBounds.Union(item.Curve.GetBoundingBox(true));
            var right = RhinoCadHost.Objects(Document).Where(o => o.Attributes.Space == ActiveSpace.ModelSpace)
                .Select(o => o.Geometry.GetBoundingBox(true)).Where(b => b.IsValid).Select(b => b.Max.X).DefaultIfEmpty(0).Max();
            // Flatten=true already returns curves in the HLD XY coordinate system. WorldToHiddenLine must not be applied a second time.
            var translate = Transform.Translation(right + UnitFactor(UnitSystem.Meters, Document.ModelUnitSystem) - outputBounds.Min.X, -outputBounds.Min.Y, 0);
            using var transaction = host.BeginTransaction(DrawingI18n.Text("drawing.transaction", locale));
            var layers = Enum.GetValues<LineWeightPreset>().ToDictionary(role => role, role => AddStyleLayer(LineStyleTable.Resolve(name, role)));
            var added = new List<Guid>();
            foreach (var item in curves)
            {
                token.ThrowIfCancellationRequested();
                Check(item.Curve.Transform(translate));
                using var attributes = new ObjectAttributes { LayerIndex = layers[item.Role], Name = $"{name} {item.Role}",
                    PlotWeightSource = ObjectPlotWeightSource.PlotWeightFromLayer, PlotColorSource = ObjectPlotColorSource.PlotColorFromLayer,
                    LinetypeSource = ObjectLinetypeSource.LinetypeFromLayer };
                Check(attributes.SetUserString(ViewTag, name));
                Check(attributes.SetUserString("MikiRhino.Drawing.Role", item.Role.ToString()));
                var id = Document.Objects.AddCurve(item.Curve, attributes);
                Check(id != Guid.Empty);
                added.Add(id);
            }
            foreach (var id in added)
            {
                var readback = host.FindObject(id).Geometry;
                var box = readback.GetBoundingBox(true);
                Check(readback is Curve curve && curve.IsValid && curve.IsPlanar(Document.ModelAbsoluteTolerance) &&
                    Math.Abs(box.Min.Z) <= Document.ModelAbsoluteTolerance && Math.Abs(box.Max.Z) <= Document.ModelAbsoluteTolerance);
            }
            token.ThrowIfCancellationRequested();
            if (pocheId is { } clipId)
            {
                var clipping = (ClippingPlaneObject)host.FindObject(clipId);
                if (clipping.Attributes.GetUserString("MikiRhino.Drawing.Poche") is { } pattern)
                {
                    var flatten = translate * Transform.PlanarProjection(Plane.WorldXY) * drawing.WorldToHiddenLine;
                    Check(int.TryParse(clipping.Attributes.GetUserString(ScaleTag), out var denominator), "drawing.invalidScale");
                    added.AddRange(SectionHatches(ids, clipping.ClippingPlaneGeometry.Plane, Plane.WorldXY, flatten, pattern, denominator, name, token));
                }
            }
            var payload = new { viewName = name, objectIds = added, sourceObjectIds = ids, clipped = clips.Count > 0,
                counts = Enum.GetValues<LineWeightPreset>().ToDictionary(role => role.ToString(), role => curves.Count(c => c.Role == role)),
                layers = layers.Keys.Select(role => LineStyleTable.Resolve(name, role)), units = Document.ModelUnitSystem.ToString() };
            _created.AddRange(added);
            transaction.Complete();
            return payload;
        }
        finally { foreach (var item in curves) item.Curve.Dispose(); }
    }

    private ViewportInfo DrawingViewport(JsonElement args, BoundingBox bounds, out Dictionary<Guid, Plane> clips)
    {
        clips = [];
        var hasName = args.TryGetProperty("namedView", out var named);
        var hasClip = args.TryGetProperty("clippingPlaneId", out var clipId);
        Check(hasName || hasClip, "drawing.viewMissing");
        ViewportInfo viewport;
        if (hasName)
        {
            var index = Document.NamedViews.FindByName(named.GetString()!);
            Check(index >= 0, "drawing.viewMissing");
            using var saved = Document.NamedViews[index];
            viewport = new ViewportInfo(saved.Viewport);
            foreach (var id in saved.ClippingPlanesIds ?? []) if (!clips.ContainsKey(id)) clips.Add(id, ClippingPlane(id));
        }
        else viewport = new ViewportInfo();
        try
        {
            if (hasClip)
            {
                var id = Guid.Parse(clipId.GetString()!);
                var plane = ClippingPlane(id);
                clips.TryAdd(id, plane);
                if (!hasName)
                {
                    Check(viewport.ChangeToParallelProjection(true));
                    // The SDK default is a valid Top/Y-up frame. Vertical cuts need a nonparallel intermediate up vector.
                    var current = viewport.CameraDirection;
                    var up = SectionCutPlane.CameraTransitionUp(new(current.X, current.Y, current.Z), new(-plane.Normal.X, -plane.Normal.Y, -plane.Normal.Z));
                    Check(viewport.SetCameraUp(new(up.X, up.Y, up.Z)));
                    Check(viewport.SetCameraDirection(-plane.Normal));
                    Check(viewport.SetCameraUp(plane.YAxis));
                    Check(viewport.SetCameraLocation(bounds.Center + plane.Normal * Math.Max(bounds.Diagonal.Length, 1)));
                    viewport.TargetPoint = bounds.Center;
                    Check(viewport.SetScreenPort(new Rectangle(0, 0, 1000, 1000)));
                }
            }
            Check(viewport.IsParallelProjection && viewport.DollyExtents(bounds, 1.05) && viewport.IsValidCamera && viewport.IsValidFrustum, "drawing.viewMissing");
            return viewport;
        }
        catch { viewport.Dispose(); throw; }
    }

    private Plane ClippingPlane(Guid id)
    {
        var clipping = host.FindObject(id) as ClippingPlaneObject;
        Check(clipping is not null && clipping.ClippingPlaneGeometry.Plane.IsValid, "drawing.viewMissing");
        return clipping!.ClippingPlaneGeometry.Plane;
    }

    private IEnumerable<(GeometryBase Geometry, Transform Transform, Guid SourceId)> Expand(RhinoObject item, Transform transform,
        Guid sourceId, HashSet<Guid> path, CancellationToken token)
    {
        _ = Document;
        token.ThrowIfCancellationRequested();
        if (item is InstanceObject instance)
        {
            var definition = instance.InstanceDefinition;
            Check(definition is not null && path.Count < 32 && path.Add(definition.Id), "drawing.geometryMissing");
            foreach (var child in definition!.GetObjects())
                foreach (var part in Expand(child, transform * instance.InstanceXform, sourceId, path, token)) yield return part;
            path.Remove(definition.Id);
        }
        else
        {
            Check(item.Geometry.IsValid && item.Geometry is Curve or Brep or Extrusion or Surface or Mesh or Rhino.Geometry.Point or PointCloud, "drawing.geometryMissing");
            yield return (item.Geometry, transform, sourceId);
        }
    }

    private int AddStyleLayer(LineStyle style)
    {
        var color = Color.FromArgb(style.Color.Red, style.Color.Green, style.Color.Blue);
        var index = Document.Layers.AddPath(style.LayerPath, color);
        Check(index >= 0);
        var layer = Document.Layers[index];
        Check(layer.IsVisible && !layer.IsLocked, "drawing.geometryMissing");
        var parentId = layer.ParentLayerId;
        while (parentId != Guid.Empty)
        {
            var parent = Document.Layers.FindId(parentId);
            Check(parent is not null && parent.IsVisible && !parent.IsLocked, "drawing.geometryMissing");
            parentId = parent!.ParentLayerId;
        }
        layer.Color = layer.PlotColor = color;
        layer.PlotWeight = style.PrintWidthMillimeters;
        if (style.LinetypeName != "Continuous")
        {
            var name = "MikiRhino Drawing " + style.LinetypeName;
            var linetype = Document.Linetypes.Find(name);
            if (linetype < 0) linetype = Document.Linetypes.Add(name, style.LinetypeName == "Dashed" ? [3.0, -1.5] : [6.0, -1.5, 1.0, -1.5]);
            Check(linetype >= 0);
            layer.LinetypeIndex = linetype;
        }
        Check(Document.Layers.Modify(layer, index, true));
        var readback = Document.Layers[index];
        Check(readback.FullPath == style.LayerPath && Math.Abs(readback.PlotWeight - style.PrintWidthMillimeters) < 1e-10);
        return index;
    }

    private object ComposeLayout(JsonElement args, CancellationToken token)
    {
        var name = LineStyleTable.ValidateViewName(args.GetProperty("layoutName").GetString()!);
        Check(!Document.Views.GetPageViews().Any(p => string.Equals(p.PageName, name, StringComparison.OrdinalIgnoreCase)), "drawing.nameExists");
        Check(Document.Layers.FindByFullPath($"Drawing Sheets::{name}", -1) < 0, "drawing.nameExists");
        var names = args.GetProperty("viewNames").EnumerateArray().Select(v => LineStyleTable.ValidateViewName(v.GetString()!)).ToArray();
        var views = names.Select(DrawingObjects).ToArray();
        var boxes = views.Select(objects => { var box = BoundingBox.Empty; foreach (var item in objects) box.Union(BoundsAtPrintScale(item)); return box; }).ToArray();
        var modelFactor = UnitFactor(Document.ModelUnitSystem, UnitSystem.Millimeters);
        var pageFactor = UnitFactor(UnitSystem.Millimeters, Document.PageUnitSystem);
        var format = Enum.Parse<PaperFormat>(args.GetProperty("paperFormat").GetString()!);
        var preset = args.TryGetProperty("titleblockPreset", out var presetArg) ? presetArg.GetString() : "None";
        Check(preset == "None" || preset == format.ToString(), "drawing.invalidPaper");
        var annotationScales = views.SelectMany(view => view).Select(o => o.Attributes.GetUserString(ScaleTag))
            .Where(s => s is not null).Distinct(StringComparer.Ordinal).ToArray();
        int? denominator = args.TryGetProperty("scaleDenominator", out var scale) ? scale.GetInt32() : null;
        Check(annotationScales.Length <= 1, "drawing.invalidScale");
        if (annotationScales.Length == 1)
        {
            Check(int.TryParse(annotationScales[0], out var annotated) && (!denominator.HasValue || denominator == annotated), "drawing.invalidScale");
            denominator = annotated;
        }
        var plan = SheetLayoutPlanner.Plan(format,
            Enum.Parse<PaperOrientation>(args.GetProperty("orientation").GetString()!),
            names.Select((viewName, i) => new DrawingViewExtent(viewName, boxes[i].Max.X - boxes[i].Min.X, boxes[i].Max.Y - boxes[i].Min.Y)).ToArray(),
            modelFactor, denominator);
        RhinoPageView? page = null;
        var previousView = Document.Views.ActiveView;
        using var transaction = host.BeginTransaction(DrawingI18n.Text("drawing.transaction", locale));
        try
        {
            page = Document.Views.AddPageView(name, plan.PageSize.WidthMillimeters * pageFactor, plan.PageSize.HeightMillimeters * pageFactor);
            Check(page is not null);
            var sheetLayer = AddStyleLayer(new(LineWeightPreset.Annotation, $"Drawing Sheets::{name}", 0.25, new(0, 0, 0), "Continuous"));
            var details = new List<Guid>();
            for (var i = 0; i < plan.Details.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                _ = Document;
                var placement = plan.Details[i];
                var rectangle = placement.Bounds;
                var detail = page!.AddDetailView(placement.ViewName,
                    new(rectangle.X * pageFactor, rectangle.Top * pageFactor), new(rectangle.Right * pageFactor, rectangle.Y * pageFactor), DefinedViewportProjection.Top);
                Check(detail is not null);
                Check(detail!.Viewport.ZoomBoundingBox(boxes[i]));
                detail.Viewport.DisplayMode = DisplayModeDescription.GetDisplayMode(DisplayModeDescription.WireframeId);
                Check(detail.CommitViewportChanges());
                detail = (DetailViewObject)host.FindObject(detail.Id);
                var paperLength = modelFactor / placement.Scale.Denominator * pageFactor;
                Check(SetDetailScale(detail, paperLength));
                detail.DetailGeometry.IsProjectionLocked = true;
                detail.Attributes.LayerIndex = sheetLayer;
                detail.Attributes.PlotWeightSource = ObjectPlotWeightSource.PlotWeightFromObject;
                detail.Attributes.PlotWeight = 0.18;
                Check(detail.CommitChanges());
                detail = (DetailViewObject)host.FindObject(detail.Id);
                Check(detail.DetailGeometry.IsProjectionLocked && detail.DetailGeometry.IsParallelProjection &&
                    detail.TryGetPaperLength(1, out var measured) && Math.Abs(measured - paperLength) <= Math.Max(1, paperLength) * 1e-8);
                VerifyDetailAnnotationSizes(detail, views[i], placement.Scale.Denominator, paperLength);
                IsolateDetail(detail, views[i]);
                details.Add(detail.Id);
            }
            var annotationIds = preset != "None" ? AddTemplate(page!, plan, args, pageFactor, sheetLayer) : AddTitleblock(page!, plan, name, args.TryGetProperty("title", out var title) ? title.GetString()! : name, pageFactor, sheetLayer);
            _ = Document;
            page!.SetPageAsActive();
            Check(page.PageIsActive && Math.Abs(page.PageWidth / pageFactor - plan.PageSize.WidthMillimeters) < 1e-6 &&
                Math.Abs(page.PageHeight / pageFactor - plan.PageSize.HeightMillimeters) < 1e-6);
            token.ThrowIfCancellationRequested();
            if (previousView is not null)
            {
                Document.Views.ActiveView = previousView;
                Check(Document.Views.ActiveView.MainViewport.Id == previousView.MainViewport.Id);
            }
            var payload = new { layoutId = page.MainViewport.Id, layoutName = name, detailIds = details, annotationIds, plan, detailsLocked = true,
                pageUnits = Document.PageUnitSystem.ToString(), modelUnits = Document.ModelUnitSystem.ToString() };
            _created.AddRange(details);
            _created.AddRange(annotationIds);
            transaction.Complete();
            return payload;
        }
        catch
        {
            // View windows can outlive failed geometry additions. Close only this newly created page while its batch still owns Undo.
            if (page is not null && Document.Views.GetPageViews().Any(p => p.MainViewport.Id == page.MainViewport.Id)) Check(page.Close());
            if (previousView is not null) Document.Views.ActiveView = previousView;
            throw;
        }
    }

    private bool SetDetailScale(DetailViewObject detail, double paperLength)
    {
#if RHINO9
        return detail.DetailGeometry.SetScale(1, LengthUnit.FromKnownUnitSystem(Document.ModelUnitSystem), paperLength, LengthUnit.FromKnownUnitSystem(Document.PageUnitSystem));
#else
        return detail.DetailGeometry.SetScale(1, Document.ModelUnitSystem, paperLength, Document.PageUnitSystem);
#endif
    }

    private RhinoObject[] DrawingObjects(string name)
    {
        var objects = RhinoCadHost.Objects(Document).Where(o => o.Attributes.GetUserString(ViewTag) == name).ToArray();
        Check(objects.Length > 0 && objects.All(o => o.Visible && o.Attributes.Space == ActiveSpace.ModelSpace && o.Geometry.IsValid && o.Geometry is Curve or Hatch or AnnotationBase), "drawing.geometryMissing");
        return objects;
    }

    private void IsolateDetail(DetailViewObject detail, RhinoObject[] selected)
    {
        var allowed = new HashSet<Guid>();
        foreach (var item in selected)
        {
            var layer = Document.Layers[item.Attributes.LayerIndex];
            while (layer is not null && allowed.Add(layer.Id))
                layer = layer.ParentLayerId == Guid.Empty ? null : Document.Layers.FindId(layer.ParentLayerId);
        }
        foreach (var layer in Document.Layers.Where(l => !l.IsDeleted).ToArray())
        {
            layer.SetPerViewportVisible(detail.Viewport.Id, allowed.Contains(layer.Id));
            Check(Document.Layers.Modify(layer, layer.Index, true));
            Check(Document.Layers[layer.Index].PerViewportIsVisible(detail.Viewport.Id) == allowed.Contains(layer.Id));
        }
        var ids = selected.Select(o => o.Id).ToHashSet();
        // Layer isolation handles the full model. Explicit overrides also exclude unrelated objects placed on an output layer later.
        foreach (var item in RhinoCadHost.Objects(Document).Where(o => o.Attributes.Space == ActiveSpace.ModelSpace && !ids.Contains(o.Id) && allowed.Contains(Document.Layers[o.Attributes.LayerIndex].Id)))
        {
            using var attributes = item.Attributes.Duplicate();
            Check(attributes.AddHideInDetailOverride(detail.Id));
            Check(Document.Objects.ModifyAttributes(item.Id, attributes, true));
            Check(host.FindObject(item.Id).Attributes.HasHideInDetailOverrideSet(detail.Id));
            _modified.Add(item.Id);
        }
    }

    private Guid[] AddTitleblock(RhinoPageView page, SheetCompositionPlan plan, string name, string title, double factor, int sheetLayer)
    {
        var ids = new List<Guid>();
        using var attributes = new ObjectAttributes { Space = ActiveSpace.PageSpace, ViewportId = page.MainViewport.Id, LayerIndex = sheetLayer,
            PlotWeight = 0.25, PlotWeightSource = ObjectPlotWeightSource.PlotWeightFromObject,
            ObjectColor = Color.Black, ColorSource = ObjectColorSource.ColorFromObject,
            PlotColor = Color.Black, PlotColorSource = ObjectPlotColorSource.PlotColorFromObject };
        var margin = plan.MarginMillimeters;
        foreach (var box in new[] { new PaperRectangle(margin, margin, plan.PageSize.WidthMillimeters - 2 * margin, plan.PageSize.HeightMillimeters - 2 * margin), plan.Titleblock })
        {
            using var curve = new Rectangle3d(new Plane(new Point3d(box.X * factor, box.Y * factor, 0), Vector3d.ZAxis), box.Width * factor, box.Height * factor).ToNurbsCurve();
            var id = Document.Objects.AddCurve(curve, attributes);
            Check(id != Guid.Empty);
            ids.Add(id);
        }
        var lineLength = Math.Max(1, (int)((plan.Titleblock.Width - 10) / 3.5));
        var text = title == name ? name : name + "\n" + title;
        var lines = text.Split('\n').SelectMany(line => Enumerable.Range(0, Math.Max(1, (line.Length + lineLength - 1) / lineLength))
            .Select(i => line.Substring(i * lineLength, Math.Min(lineLength, line.Length - i * lineLength))))
            .Append(plan.Details[0].Scale.ToString()).ToArray();
        Check(lines.Length <= 5, "drawing.invalidName");
        for (var i = 0; i < lines.Length; i++)
        {
            var plane = new Plane(new Point3d((plan.Titleblock.X + 5) * factor, (plan.Titleblock.Top - 7 - i * 5) * factor, 0), Vector3d.ZAxis);
            var id = Document.Objects.AddText(lines[i], plane, 3.5 * factor, "Arial", false, false, attributes);
            Check(id != Guid.Empty);
            ids.Add(id);
        }
        foreach (var id in ids) Check(host.FindObject(id).Attributes.Space == ActiveSpace.PageSpace && host.FindObject(id).Attributes.ViewportId == page.MainViewport.Id);
        return ids.ToArray();
    }

    private object ExportPdf(JsonElement args, CancellationToken token)
    {
        try
        {
            var target = PdfOutputGuard.Prepare(args.GetProperty("path").GetString()!, args.GetProperty("overwrite").GetBoolean());
            var ids = Ids(args, "layoutIds");
            var pages = Document.Views.GetPageViews();
            var selected = ids.Select(id => pages.SingleOrDefault(page => page.MainViewport.Id == id)
                ?? throw DrawingI18n.Error("drawing.viewMissing", locale)).ToArray();
            var layoutNames = selected.Select(page => page.PageName).ToArray();
            var pdf = FilePdf.Create();
            Check(pdf is not null);
            pdf!.LayersAsOptionalContentGroups = true;
            foreach (var page in selected)
            {
                token.ThrowIfCancellationRequested();
                using var settings = new ViewCaptureSettings(page, 300)
                {
                    Document = Document, RasterMode = false, UsePrintWidths = true,
                    DrawGrid = false, DrawAxis = false, DrawBackground = false, DrawClippingPlanes = false,
                    DrawLights = false, DrawSelectedObjectsOnly = false, DrawLockedObjects = true,
                    DrawMargins = false, MatchLinetypePatternDefinition = true, LinetypeWidthUnitsArePageLengths = true
                };
                Check(settings.IsValid && !settings.RasterMode);
                Check(pdf.AddPage(settings) >= 0);
            }
            _ = Document;
            var artifact = target.Publish(stream => { _ = Document; pdf.Write(stream); }, token);
            // Publication is a filesystem effect. No CAD transaction or post-publication cancellation claims to undo it.
            return new { artifact, layoutIds = ids, layoutNames, vector = true, cadUndoable = false };
        }
        catch (Exception error)
        {
            error.Data["cadUndoable"] = false;
            if (error is not OperationCanceledException && error.Data["i18nKey"] is null) error.Data["i18nKey"] = "drawing.pdfFailed";
            throw;
        }
    }

    private double UnitFactor(UnitSystem from, UnitSystem to)
    {
        Check(from is not (UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits) &&
            to is not (UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits), "drawing.invalidUnits");
        var factor = RhinoMath.UnitScale(from, to);
        Check(double.IsFinite(factor) && factor > 0, "drawing.invalidUnits");
        return factor;
    }

    private static Guid[] Ids(JsonElement args, string key) => args.GetProperty(key).EnumerateArray().Select(id => Guid.Parse(id.GetString()!)).ToArray();
    private void Check(bool success, string key = "drawing.nativeFailed")
    {
        if (!success) throw key.StartsWith("host.", StringComparison.Ordinal) ? HostMessages.Error(key, locale) : DrawingI18n.Error(key, locale);
    }
}
