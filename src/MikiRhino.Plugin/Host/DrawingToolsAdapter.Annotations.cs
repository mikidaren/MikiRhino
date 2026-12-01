using System.Globalization;
using System.Text.Json;
using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace MikiRhino.Plugin.Host;

public sealed partial class DrawingToolsAdapter
{
    private DrawingProductionPolicy Sizing(int denominator) => new(denominator,
        UnitFactor(UnitSystem.Millimeters, Document.ModelUnitSystem), UnitFactor(UnitSystem.Millimeters, Document.PageUnitSystem),
        Document.LayoutSpaceAnnotationScalingEnabled, Document.ModelSpaceAnnotationScalingEnabled,
        Document.ModelSpaceHatchScalingEnabled, Document.ModelSpaceHatchScale);

    private IReadOnlyList<Guid> SectionHatches(Guid[] ids, Plane section, Plane output, Transform transform,
        string pattern, int denominator, string? viewName, CancellationToken token)
    {
        var tolerance = Document.ModelAbsoluteTolerance;
        var curves = new List<Curve>();
        var solidIds = new List<int>();
        var nextSolid = 0;
        try
        {
            foreach (var source in ids.Select(host.FindObject))
            {
                Check(source.Visible && source.Attributes.Space == ActiveSpace.ModelSpace, "drawing.geometryMissing");
                foreach (var part in Expand(source, Transform.Identity, source.Id, [], token))
                {
                    using var brep = part.Geometry switch
                    {
                        Brep b => b.DuplicateBrep(), Extrusion e => e.ToBrep(), Surface s => s.ToBrep(),
                        _ => null
                    };
                    if (brep is null || !brep.IsSolid) continue; // Curves and open surfaces contribute linework, not material at the cut.
                    Check(brep.Transform(part.Transform), "drawing.geometryMissing");
                    var bounds = brep.GetBoundingBox(section);
                    if (bounds.Min.Z > tolerance || bounds.Max.Z < -tolerance) continue;
                    Check(Intersection.BrepPlane(brep, section, tolerance, out var cuts, out _), "drawing.invalidLoops");
                    try
                    {
                        var joined = Curve.JoinCurves(cuts, tolerance);
                        curves.AddRange(joined);
                        solidIds.AddRange(Enumerable.Repeat(nextSolid++, joined.Length));
                    }
                    finally { foreach (var cut in cuts) cut.Dispose(); }
                    Check(curves.Count <= 256, "drawing.invalidLoops");
                }
            }
            var toXY = Transform.PlaneToPlane(output, Plane.WorldXY) * transform;
            var rings = new List<IReadOnlyList<Point2D>>();
            var byStart = new Dictionary<Point2D, Curve>();
            foreach (var curve in curves)
            {
                token.ThrowIfCancellationRequested();
                Check(curve.IsClosed && curve.Transform(toXY), "drawing.invalidLoops");
                using var approximation = curve.TryGetPolyline(out var polyline) ? null : curve.ToPolyline(tolerance / 4, Math.PI / 90, 0, 0);
                if (approximation is not null) Check(approximation.TryGetPolyline(out polyline), "drawing.invalidLoops");
                Check(polyline is { Count: >= 4 and <= 4096 } && polyline.All(p => Math.Abs(p.Z) <= tolerance), "drawing.invalidLoops");
                var points = polyline!.Select(p => new Point2D(p.X, p.Y)).ToArray();
                Check(byStart.TryAdd(points[0], curve), "drawing.invalidLoops");
                rings.Add(points);
            }
            var plans = SectionPochePlanner.Plan(rings, solidIds, pattern, patternScale: 1, tolerance);
            var layer = AddStyleLayer(new(LineWeightPreset.Cut, "Drawing::Section::Poche", 0.25, new(45, 45, 45), "Continuous"));
            var spacing = pattern == "Solid" ? 0 : Sizing(denominator).HatchLineSpacing();
            var index = HatchPatternIndex(pattern, spacing);
            using var attributes = new ObjectAttributes { LayerIndex = layer };
            if (viewName is not null)
            {
                Check(attributes.SetUserString(ViewTag, viewName));
                if (pattern != "Solid" && denominator > 1) Check(attributes.SetUserString(ScaleTag, denominator.ToString(CultureInfo.InvariantCulture)));
            }
            var added = new List<Guid>();
            foreach (var plan in plans)
            {
                token.ThrowIfCancellationRequested();
                // Polylines determine topology only. Keep the original analytic boundaries in the document hatch.
                using var hatch = Hatch.Create(output, byStart[plan.OuterLoop[0]], plan.InnerHoleLoops.Select(h => byStart[h[0]]), index, 0, plan.PatternScale);
                Check(hatch?.IsValid == true);
                var id = Document.Objects.AddHatch(hatch, attributes);
                Check(id != Guid.Empty && host.FindObject(id).Geometry is Hatch);
                var readback = (Hatch)host.FindObject(id).Geometry;
                var outer = readback.Get3dCurves(true) ?? [];
                var holes = readback.Get3dCurves(false) ?? [];
                try
                {
                    Check(readback.IsValid && readback.PatternIndex == index && outer.Length == 1 && holes.Length == plan.InnerHoleLoops.Count &&
                        outer.Concat(holes).All(loop => loop.IsClosed && loop.IsValid) &&
                        Math.Abs(readback.PatternScale - plan.PatternScale) <= 1e-8 * plan.PatternScale);
                }
                finally { foreach (var loop in outer.Concat(holes)) loop.Dispose(); }
                added.Add(id);
            }
            return added;
        }
        finally { foreach (var curve in curves) curve.Dispose(); }
    }

    private int HatchPatternIndex(string pattern, double spacing)
    {
        var name = pattern == "Solid" ? "MikiRhino Solid" : "MikiRhino " + pattern + " " + spacing.ToString("R", CultureInfo.InvariantCulture);
        int Verify(HatchPattern saved)
        {
            var count = pattern switch { "Solid" => 0, "DiagonalCross" => 2, _ => 1 };
            Check(saved.FillType == (count == 0 ? HatchPatternFillType.Solid : HatchPatternFillType.Lines) &&
                saved.HatchLineCount == count, "drawing.nameExists");
            for (var i = 0; i < count; i++)
            {
                using var line = saved.HatchLineAt(i);
                Check(line.IsValid && line.DashCount == 0 && Math.Abs(line.Offset.X) <= spacing * 1e-8 && Math.Abs(line.Angle - (i == 0 ? Math.PI / 4 : 3 * Math.PI / 4)) < 1e-9 &&
                    Math.Abs(line.Offset.Y - spacing) <= spacing * 1e-8, "drawing.nameExists");
            }
            return saved.Index;
        }
        if (Document.HatchPatterns.FindName(name) is { } existing) return Verify(existing);
        using var definition = new HatchPattern { Name = name, FillType = pattern == "Solid" ? HatchPatternFillType.Solid : HatchPatternFillType.Lines };
        if (pattern != "Solid")
        {
            foreach (var angle in pattern == "DiagonalCross" ? new[] { Math.PI / 4, 3 * Math.PI / 4 } : new[] { Math.PI / 4 })
            {
                using var line = new HatchLine { Angle = angle, Offset = new(0, spacing) };
                Check(definition.AddHatchLine(line) >= 0);
            }
        }
        var index = Document.HatchPatterns.Add(definition);
        Check(index >= 0);
        return Verify(Document.HatchPatterns.FindIndex(index));
    }

    private object AddDimensions(JsonElement args, CancellationToken token)
    {
        var name = LineStyleTable.ValidateViewName(args.GetProperty("viewName").GetString()!);
        var source = DrawingObjects(name);
        var bounds = BoundingBox.Empty;
        foreach (var item in source.Where(o => o.Geometry is Curve && o.Attributes.GetUserString("MikiRhino.Drawing.Role") is not null))
            bounds.Union(item.Geometry.GetBoundingBox(true));
        Check(bounds.IsValid, "drawing.geometryMissing");
        var factor = UnitFactor(UnitSystem.Meters, Document.ModelUnitSystem);
        double[] Numbers(string property) => args.TryGetProperty(property, out var numbers) ? numbers.EnumerateArray().Select(n => n.GetDouble()).ToArray() : [];
        var sizing = Sizing(args.GetProperty("scaleDenominator").GetInt32());
        var scaleTag = sizing.Denominator.ToString(CultureInfo.InvariantCulture);
        Check(source.All(o => o.Attributes.GetUserString(ScaleTag) is not { } scale || scale == scaleTag), "drawing.invalidScale");
        var plan = DimensionChainPlanner.Plan(bounds.Diagonal.X / factor, bounds.Diagonal.Y / factor, Numbers("coordinatesM"),
            Enum.Parse<DimensionEdge>(args.GetProperty("edge").GetString()!), args.GetProperty("scaleDenominator").GetInt32(),
            Numbers("levelsM"), args.TryGetProperty("datumLabel", out var datum) ? datum.GetString()! : "",
            args.TryGetProperty("datumHeightM", out var datumY) ? datumY.GetDouble() : 0);
        using var transaction = host.BeginTransaction(DrawingI18n.Text("drawing.transaction", locale));
        var layer = AddStyleLayer(new(LineWeightPreset.Annotation, "Drawing::Dimensions", 0.18, new(0, 0, 0), "Continuous"));
        using var attributes = new ObjectAttributes { LayerIndex = layer };
        Check(attributes.SetUserString(ViewTag, name));
        Point3d Point(Point2D p) => new(bounds.Min.X + p.X * factor, bounds.Min.Y + p.Y * factor, 0);
        var priorAnnotations = source.Where(o => o.Attributes.GetUserString("MikiRhino.Drawing.DimensionEdge") is not null).ToArray();
        Check(attributes.SetUserString(ScaleTag, scaleTag));
        var edgeName = args.GetProperty("edge").GetString()!;
        Check(!priorAnnotations.Any(o => o.Attributes.GetUserString("MikiRhino.Drawing.DimensionEdge") == edgeName), "drawing.dimensionFit");
        Check(attributes.SetUserString("MikiRhino.Drawing.DimensionEdge", edgeName));
        var textBoxes = new List<BoundingBox>();
        var lineBoxes = new List<(BoundingBox Bounds, int Owner)>();
        foreach (var item in plan.Dimensions)
        {
            token.ThrowIfCancellationRequested();
            var first = Point(item.Start);
            var second = Point(item.End);
            var style = Document.DimStyles.Current;
            using var dimension = LinearDimension.Create(AnnotationType.Aligned, style, Plane.WorldXY, Vector3d.XAxis,
                first, second, Point(item.LinePoint), 0);
            Check(dimension is not null);
            SizeAnnotation(dimension!, sizing.AnnotationHeight, sizing.AnnotationModelScale);
            dimension!.DimensionLineExtension = 0;
            dimension.SuppressExtension1 = item.ShareStartExtension;
            dimension.SuppressExtension2 = false;
            dimension.FixedLengthExtensionOn = false;
            dimension.DistanceScale = 1;
            dimension.TextLocation = DimensionStyle.TextLocation.InDimLine;
            dimension.SetDimensionLengthDisplayWithZeroSuppressionReset(DimensionStyle.LengthDisplay.Meters);
            dimension.LengthFactor = 1;
            dimension.LengthRoundoff = 0;
            dimension.LengthResolution = 8;
            dimension.ZeroSuppression = DimensionStyle.ZeroSuppression.SuppressTrailing;
            dimension.AltUnitsDisplay = false;
            dimension.ToleranceFormat = DimensionStyle.ToleranceDisplayFormat.None;
            dimension.Prefix = "";
            dimension.Suffix = " m";
            dimension.TextFormula = "<>";
            var id = Document.Objects.AddLinearDimension(dimension, attributes);
            Check(id != Guid.Empty && host.FindObject(id).Geometry is LinearDimension measured && measured.IsValid &&
                measured.TextFormula == "<>" && Math.Abs(measured.NumericValue - first.DistanceTo(second)) <= Document.ModelAbsoluteTolerance);
            using var printCopy = (LinearDimension)PrintCopy((AnnotationBase)host.FindObject(id).Geometry, sizing);
            var pieces = printCopy.Explode();
            try
            {
                var texts = pieces.OfType<TextEntity>().ToArray();
                Check(texts.Length == 1 && texts[0].PlainText.EndsWith(" m", StringComparison.Ordinal), "drawing.dimensionFit");
                var box = texts[0].GetBoundingBox(true);
                Check(box.IsValid, "drawing.dimensionFit");
                var owner = textBoxes.Count;
                textBoxes.Add(box);
                lineBoxes.AddRange(pieces.OfType<Curve>().Select(curve => (curve.GetBoundingBox(true), owner)));
            }
            finally { foreach (var piece in pieces) piece.Dispose(); }
            _created.Add(id);
        }
        foreach (var marker in plan.Elevations)
        {
            token.ThrowIfCancellationRequested();
            var p = Point(marker.Point);
            var h = marker.TextHeightM * factor;
            lineBoxes.Add((new BoundingBox(p, p + new Vector3d(2 * h, h, 0)), -1));
            AddPolyline([p, p + new Vector3d(h, h, 0), p + new Vector3d(2 * h, 0, 0), p], attributes, _created);
            var plane = new Plane(p + new Vector3d(3 * h, 0, 0), Vector3d.ZAxis);
            var id = AddLabel((marker.Label + " " + marker.DatumLabel).TrimEnd(), plane, sizing.AnnotationHeight, attributes, _created, sizing.AnnotationModelScale);
            var boundsAtPrint = LabelBounds(plane.Origin, h, marker.Label.Length + marker.DatumLabel.Length + 1);
            using var markerAttributes = host.FindObject(id).Attributes.Duplicate();
            Check(markerAttributes.SetUserString("MikiRhino.Drawing.MarkerBounds", string.Join(" ", new[] { boundsAtPrint.Min.X, boundsAtPrint.Min.Y,
                boundsAtPrint.Max.X, boundsAtPrint.Max.Y }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))));
            Check(Document.Objects.ModifyAttributes(id, markerAttributes, true));
            var labelBounds = BoundsAtPrintScale(host.FindObject(id));
            labelBounds.Union(boundsAtPrint);
            textBoxes.Add(labelBounds);
        }
        var priorLabelsAndMarkers = new List<BoundingBox>();
        var priorLines = new List<BoundingBox>();
        foreach (var o in priorAnnotations)
        {
            if (o.Geometry is LinearDimension oldDimension)
            {
                using var oldCopy = (LinearDimension)PrintCopy(oldDimension, sizing);
                var components = oldCopy.Explode();
                try
                {
                    priorLabelsAndMarkers.AddRange(components.OfType<TextEntity>().Select(text => text.GetBoundingBox(true)));
                    priorLines.AddRange(components.OfType<Curve>().Select(curve => curve.GetBoundingBox(true)));
                }
                finally { foreach (var component in components) component.Dispose(); }
                continue;
            }
            var box = BoundsAtPrintScale(o);
            if (o.Attributes.GetUserString("MikiRhino.Drawing.MarkerBounds") is { } encoded)
            {
                var values = encoded.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                Check(values.Length == 4 && values.All(double.IsFinite), "drawing.dimensionFit");
                box.Union(new BoundingBox(new Point3d(values[0], values[1], 0), new Point3d(values[2], values[3], 0)));
            }
            priorLabelsAndMarkers.Add(box);
        }
        static PaperRectangle Rectangle(BoundingBox b) => new(b.Min.X, b.Min.Y, b.Diagonal.X, b.Diagonal.Y);
        foreach (var line in lineBoxes)
            Check(!priorLabelsAndMarkers.Any(old => DrawingProductionPolicy.Intersects(Rectangle(old), Rectangle(line.Bounds))) &&
                (line.Owner >= 0 || !priorLines.Any(old => DrawingProductionPolicy.Intersects(Rectangle(old), Rectangle(line.Bounds)))), "drawing.dimensionFit");
        for (var i = 0; i < textBoxes.Count; i++)
        {
            var box = textBoxes[i];
            Check(box.IsValid && !textBoxes.Skip(i + 1).Any(other => BoundingBox.Intersection(box, other).IsValid) &&
                !lineBoxes.Any(line => line.Owner != i && BoundingBox.Intersection(box, line.Bounds).IsValid) &&
                !priorLabelsAndMarkers.Concat(priorLines).Any(old => BoundingBox.Intersection(box, old).IsValid), "drawing.dimensionFit");
        }
        token.ThrowIfCancellationRequested();
        _ = Document;
        transaction.Complete();
        return new { viewName = name, dimensionCount = plan.Dimensions.Count, elevationCount = plan.Elevations.Count };
    }

    private static void SizeAnnotation(AnnotationBase annotation, double height, double modelScale)
    {
        annotation.DimensionScale = modelScale;
        annotation.TextHeight = height;
        if (annotation is LinearDimension dim)
        {
            dim.ArrowSize = height * 0.65;
            dim.ExtensionLineOffset = height * 0.25;
            dim.ExtensionLineExtension = height * 0.25;
        }
    }

    // Layout extents and collisions need the glyph sizes at print scale. Model viewport scaling can differ by design.
    private static AnnotationBase PrintCopy(AnnotationBase source, DrawingProductionPolicy sizing)
    {
        var copy = (AnnotationBase)source.Duplicate();
        SizeAnnotation(copy, 2.5 * sizing.Denominator * sizing.ModelUnitsPerMm, 1);
        return copy;
    }

    private BoundingBox BoundsAtPrintScale(RhinoObject item)
    {
        if (item.Geometry is not AnnotationBase annotation || item.Attributes.GetUserString(ScaleTag) is not { } tag)
            return item.Geometry.GetBoundingBox(true);
        Check(int.TryParse(tag, out var denominator), "drawing.invalidScale");
        using var copy = PrintCopy(annotation, Sizing(denominator));
        return copy.GetBoundingBox(true);
    }

    private void VerifyDetailAnnotationSizes(DetailViewObject detail, IEnumerable<RhinoObject> objects, int denominator, double pageUnitsPerModelUnit)
    {
        var sizing = Sizing(denominator);
        foreach (var item in objects.Where(o => o.Attributes.GetUserString(ScaleTag) is not null))
        {
            if (item.Geometry is AnnotationBase annotation)
            {
                var actualScale = AnnotationBase.GetDimensionScale(Document, annotation.DimensionStyle, detail.Viewport);
                var printedMm = annotation.TextHeight * actualScale * pageUnitsPerModelUnit / sizing.PageUnitsPerMm;
                Check(Math.Abs(printedMm - 2.5) <= 1e-5, "drawing.invalidScale");
            }
            else if (item.Geometry is Hatch hatch)
            {
                var pattern = Document.HatchPatterns.FindIndex(hatch.PatternIndex);
                Check(pattern is not null && pattern.HatchLineCount > 0, "drawing.invalidScale");
                using var line = pattern!.HatchLineAt(0);
                var expectedSpacing = sizing.HatchLineSpacing();
                Check(Math.Abs(line.Offset.Y * hatch.PatternScale - expectedSpacing) <= 1e-8 * expectedSpacing, "drawing.invalidScale");
            }
        }
    }

    private static BoundingBox LabelBounds(Point3d origin, double height, int characters) =>
        new(origin - new Vector3d(0, height * 0.35, 0), origin + new Vector3d((characters + 1) * height, 1.5 * height, 0));

    private void AddPolyline(IEnumerable<Point3d> points, ObjectAttributes attributes, List<Guid> ids)
    {
        var id = Document.Objects.AddPolyline(points, attributes);
        Check(id != Guid.Empty && host.FindObject(id).Geometry is Curve { IsValid: true });
        ids.Add(id);
    }

    private Guid AddLabel(string text, Plane plane, double height, ObjectAttributes attributes, List<Guid> ids, double? modelScale = null)
    {
        Check(!text.Any(char.IsControl) && !text.Contains("%<", StringComparison.Ordinal), "drawing.invalidName");
        using var annotation = new TextEntity { DimensionStyleId = Document.DimStyles.Current.Id, Plane = plane, PlainText = text,
            TextHeight = height, DimensionScale = modelScale ?? 1 };
        var id = Document.Objects.AddText(annotation, attributes);
        Check(id != Guid.Empty && host.FindObject(id).Geometry is TextEntity entity && entity.IsValid && entity.PlainText == text);
        ids.Add(id);
        return id;
    }

    private Guid[] AddTemplate(RhinoPageView page, SheetCompositionPlan sheet, JsonElement args, double factor, int layer)
    {
        var template = TitleblockTemplateEngine.Plan(sheet.Format, sheet.Orientation, sheet.Details[0].Scale);
        var ids = new List<Guid>();
        using var attributes = new ObjectAttributes { Space = ActiveSpace.PageSpace, ViewportId = page.MainViewport.Id, LayerIndex = layer };
        Point3d P(double x, double y) => new(x * factor, y * factor, 0);
        void Frame(PaperRectangle r) => AddPolyline([P(r.X, r.Y), P(r.Right, r.Y), P(r.Right, r.Top), P(r.X, r.Top), P(r.X, r.Y)], attributes, ids);
        string Value(string field, string fallback = "") => args.TryGetProperty(field, out var value) ? value.GetString()! : fallback;
        Frame(template.OuterBorder);
        Frame(template.InnerFrame);
        foreach (var (key, box) in template.Cells)
        {
            Frame(box);
            var value = key switch
            {
                "Project" => Value("projectName"), "DrawingTitle" => Value("drawingTitle", Value("title", page.PageName)),
                "SheetNumber" => Value("sheetNumber", page.PageName), "Scale" => sheet.Details[0].Scale.ToString(),
                "Date" => Value("date"), "Revision" => Value("revision"), _ => ""
            };
            AddLabel(DrawingI18n.Text("drawing.cell." + key, locale), new Plane(P(box.X + 2, box.Top - 5), Vector3d.ZAxis), 2.3 * factor, attributes, ids);
            if (value.Length == 0) continue;
            var h = Math.Min(3.3, (box.Width - 4) / Math.Max(1, value.Length));
            Check(h >= 1.5, "drawing.doesNotFit");
            var id = AddLabel(value, new Plane(P(box.X + 2, box.Y + 3), Vector3d.ZAxis), h * factor, attributes, ids);
            var bounds = host.FindObject(id).Geometry.GetBoundingBox(true);
            Check(bounds.IsValid && bounds.Min.X >= box.X * factor && bounds.Max.X <= box.Right * factor &&
                bounds.Min.Y >= box.Y * factor && bounds.Max.Y <= box.Top * factor, "drawing.doesNotFit");
        }
        foreach (var polyline in new[] { template.NorthArrow, template.ScaleBar })
            AddPolyline(polyline.Select(p => P(p.X, p.Y)), attributes, ids);
        AddLabel("N", new Plane(P(25, 45), Vector3d.ZAxis), 2.5 * factor, attributes, ids);
        AddLabel("0", new Plane(P(38, 28), Vector3d.ZAxis), 2.5 * factor, attributes, ids);
        AddLabel(template.ScaleLengthM.ToString("0.###", CultureInfo.InvariantCulture) + " m",
            new Plane(P(74, 28), Vector3d.ZAxis), 2.5 * factor, attributes, ids);
        foreach (var id in ids)
            Check(host.FindObject(id).Attributes.Space == ActiveSpace.PageSpace && host.FindObject(id).Attributes.ViewportId == page.MainViewport.Id);
        return ids.ToArray();
    }
}
