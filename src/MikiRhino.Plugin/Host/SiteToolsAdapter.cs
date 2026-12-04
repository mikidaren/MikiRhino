using System.Drawing;
using System.Globalization;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.UI;
using MikiRhino.Tools.Site;
using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Site input is read after the workspace safety gate, outside the UI thread and the atomic CAD batch.</summary>
internal sealed partial class SiteToolsAdapter(RhinoCadHost host, IPreviewConduit preview, string locale)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string BoundaryLayer = "Site::Boundary";
    private const string BuildingsLayer = "Site::Buildings";

    internal async Task<ToolCallResult> ImportAsync(JsonElement args, ToolExecutionContext context)
    {
        try
        {
            var descriptor = SiteToolDefinitions.ForLocale(locale).Single(item => item.Name == "site_fetch_osm");
            if (!ToolArgumentValidator.IsValid(args, descriptor.Parameters)) throw HostMessages.Error("host.invalidArguments", locale);
            var roadOptions = RoadSurfaceOptions.Read(args);
            var local = args.TryGetProperty("localFilePath", out var file);
            var hasLatitude = args.TryGetProperty("latitude", out var latitude);
            var hasLongitude = args.TryGetProperty("longitude", out var longitude);
            if (hasLatitude != hasLongitude || !local && !hasLatitude || local && args.TryGetProperty("endpointUrl", out _))
                throw HostMessages.Error("host.invalidArguments", locale);
            SiteOrigin? origin = hasLatitude ? new(latitude.GetDouble(), longitude.GetDouble(),
                args.TryGetProperty("radiusM", out var radius) ? radius.GetDouble() : local ? 2500 : 500) : null;
            var explicitEndpoint = args.TryGetProperty("endpointUrl", out var url) ? url.GetString()! : null;
            var endpoint = local ? null : OverpassQueryBuilder.ValidateEndpoint(explicitEndpoint ?? OverpassQueryBuilder.DefaultEndpoint);
            var path = local ? file.GetString()! : null;
            var before = await UiThread.Run(() =>
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (context.DocumentSerial != host.DocumentSerial) throw HostMessages.Error("host.documentChanged", locale);
                var document = host.BoundDocument();
                if (document.CurrentUndoRecordSerialNumber != 0 || host.OwnsTransaction) throw HostMessages.Error("host.transactionActive", locale);
                return Fingerprint(document, context.CancellationToken);
            }).ConfigureAwait(false);
            var description = SiteHostMessages.Text(local ? "local" : "network", locale) + "\n\n" +
                (local ? path : (explicitEndpoint is null ? string.Join("\n", OverpassQueryBuilder.DefaultEndpoints) : endpoint!.AbsoluteUri) +
                    "\n" + JsonSerializer.Serialize(origin, Json)) +
                "\nDocumentSerial: " + host.DocumentSerial.ToString(CultureInfo.InvariantCulture);
            var settingsPath = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "MikiRhino", "settings.json");
            var settings = await new SettingsStore(settingsPath).LoadAsync(context.CancellationToken).ConfigureAwait(false);
            var gate = new SafetyGate(settings.Yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval,
                (request, token) => SiteApproval.RequestAsync(host, request, locale, token));
            var result = await SiteImportOperation.RunAsync(
                token => gate.RequestApprovalAsync(new(Guid.NewGuid().ToString("N"), ApprovalKind.DestructiveChange,
                    SiteHostMessages.Text("title", locale), description), token),
                async token =>
                {
                    if (local) return await OsmSiteParser.ParseFileAsync(path!, origin, token).ConfigureAwait(false);
                    using var fetcher = new OsmSiteFetcher();
                    return await fetcher.FetchAsync(origin!, explicitEndpoint is null ? null : endpoint!.AbsoluteUri, token).ConfigureAwait(false);
                },
                (model, token) => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var document = host.BoundDocument();
                    if (Fingerprint(document, token) != before) throw SiteHostMessages.Error("drift", locale);
                    return Create(document, model, roadOptions, token);
                }), context.CancellationToken).ConfigureAwait(false);
            return result.Approved ? result.Result! : Result(false, new { error = SiteHostMessages.Text("denied", locale), i18nKey = "site.host.denied" });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            var key = error.Data["i18nKey"] as string ?? "site.host.failed";
            return Result(false, new { error = Message(key), i18nKey = key, detail = new
            {
                endpointHost = error.Data["endpointHost"] as string,
                statusCode = error.Data["statusCode"] is int status ? (int?)status : null,
                failureStage = error.Data["failureStage"] as string ?? "import"
            } });
        }
    }

    internal ToolCallResult Analyze(JsonElement args, CancellationToken token)
    {
        var doc = host.BoundDocument();
        var scale = MetresToDocument(doc);
        var buildings = new List<SiteBuilding>();
        foreach (var obj in RhinoCadHost.Objects(doc).Where(obj => doc.Layers[obj.Attributes.LayerIndex]?.FullPath == BuildingsLayer))
        {
            token.ThrowIfCancellationRequested();
            if (obj.Geometry is not Extrusion extrusion || !extrusion.IsValid || !extrusion.IsSolid ||
                Math.Abs(extrusion.PathEnd.X - extrusion.PathStart.X) > doc.ModelAbsoluteTolerance ||
                Math.Abs(extrusion.PathEnd.Y - extrusion.PathStart.Y) > doc.ModelAbsoluteTolerance)
                throw SiteHostMessages.Error("geometry", locale);
            var height = Math.Abs(extrusion.PathEnd.Z - extrusion.PathStart.Z) / scale;
            var rings = new List<IReadOnlyList<SitePoint2D>>();
            for (var index = 0; index < extrusion.ProfileCount; index++)
            {
                using var curve = extrusion.Profile3d(index, 0);
                rings.Add(ReadRing(curve, scale));
                using var top = extrusion.Profile3d(index, 1);
                var topRing = ReadRing(top, scale);
                if (topRing.Count != rings[^1].Count || topRing.Where((point, i) =>
                    Math.Abs(point.X - rings[^1][i].X) > 1e-6 || Math.Abs(point.Y - rings[^1][i].Y) > 1e-6).Any())
                    throw SiteHostMessages.Error("geometry", locale);
            }
            double? levels = null;
            // A scaled building must not retain a stale floor count from its original OSM import.
            if (double.TryParse(obj.Attributes.GetUserString("osm:height_m"), NumberStyles.Float, CultureInfo.InvariantCulture, out var taggedHeight) &&
                Math.Abs(taggedHeight - height) < 1e-6 &&
                double.TryParse(obj.Attributes.GetUserString("osm:levels"), NumberStyles.Float, CultureInfo.InvariantCulture, out var count) &&
                double.IsFinite(count) && count > 0) levels = count;
            buildings.Add(new(obj.Attributes.GetUserString("osm:id") ?? obj.Id.ToString("D"), rings[0], height, levels,
                obj.Attributes.GetUserString("osm:name"), obj.Attributes.GetUserString("osm:use")) { HolesM = rings.Skip(1).ToArray() });
        }
        IReadOnlyList<SitePoint2D> boundary;
        if (args.TryGetProperty("sitePolygonM", out var polygon))
            boundary = polygon.Deserialize<SitePoint2D[]>(Json) ?? throw HostMessages.Error("host.invalidArguments", locale);
        else
        {
            var boundaries = RhinoCadHost.Objects(doc).Where(obj => doc.Layers[obj.Attributes.LayerIndex]?.FullPath == BoundaryLayer).ToArray();
            if (boundaries.Length != 1 || boundaries[0].Geometry is not Curve curve) throw SiteHostMessages.Error("missing", locale);
            boundary = ReadRing(curve, scale);
        }
        double Number(string key) => args.TryGetProperty(key, out var value) ? value.GetDouble() : 0;
        var report = SiteUrbanMetricsEngine.Analyze(buildings, boundary, Number("frontSetbackM"), Number("sideSetbackM"), Number("rearSetbackM"));
        if (!args.TryGetProperty("preview", out var enabled) || enabled.GetBoolean())
        {
            using var envelope = report.BuildableEnvelopePolygonM is { Count: >= 3 } ring ? Polyline(ring, scale) : null;
            var anchor = boundary[0];
            using var text = new TextDot(SiteHostMessages.Text("summary", locale, report.BuildingCount,
                report.EstimatedContextFar, report.SiteCoverageRatio, report.HeightP90M), new Point3d(anchor.X * scale, anchor.Y * scale, 0));
            var items = new List<PreviewItem> { new(Guid.NewGuid(), PreviewKind.Highlight, text) };
            if (envelope is not null) items.Add(new(Guid.NewGuid(), PreviewKind.Add, envelope));
            token.ThrowIfCancellationRequested();
            host.MonitorPreview(preview.Clear);
            preview.SetPreview(items);
        }
        return Result(true, report);
    }

    private ToolCallResult Create(RhinoDoc doc, SiteContextModel model, RoadSurfaceOptions roadOptions, CancellationToken token)
    {
        var scale = MetresToDocument(doc);
        var created = new List<Guid>();
        var bounds = BoundingBox.Empty;
        using var transaction = host.BeginTransaction(SiteHostMessages.Text("title", locale));
        var boundaryLayer = Layer(doc, BoundaryLayer, Color.DarkGray);
        var buildingLayer = Layer(doc, BuildingsLayer, Color.LightGray);
        var waterLayer = Layer(doc, "Site::Water", Color.SteelBlue);
        var parkLayer = Layer(doc, "Site::Parks", Color.ForestGreen);
        var ring = Enumerable.Range(0, 97).Select(index => new SitePoint2D(
            model.RadiusM * Math.Cos(index * Math.PI / 48), model.RadiusM * Math.Sin(index * Math.PI / 48))).ToArray();
        ring[^1] = ring[0];
        using (var boundary = Polyline(ring, scale))
        using (var attributes = new ObjectAttributes { LayerIndex = boundaryLayer })
        {
            attributes.SetUserString("osm:origin", JsonSerializer.Serialize(model.Origin, Json));
            Add(boundary, attributes);
        }
        foreach (var building in model.Buildings)
        {
            token.ThrowIfCancellationRequested();
            using var outline = Polyline(building.FootprintM, scale);
            if (outline.ClosedCurveOrientation(Plane.WorldXY) == CurveOrientation.Clockwise) outline.Reverse();
            using var extrusion = new Extrusion();
            if (!extrusion.SetPathAndUp(Point3d.Origin, new Point3d(0, 0, building.HeightM * scale), Vector3d.YAxis) ||
                !extrusion.SetOuterProfile(outline, true)) throw SiteHostMessages.Error("geometry", locale);
            foreach (var hole in building.HolesM)
            {
                using var inner = Polyline(hole, scale);
                if (inner.ClosedCurveOrientation(Plane.WorldXY) == CurveOrientation.CounterClockwise) inner.Reverse();
                if (!extrusion.AddInnerProfile(inner)) throw SiteHostMessages.Error("geometry", locale);
            }
            if (!extrusion.IsValid || !extrusion.IsSolid) throw SiteHostMessages.Error("geometry", locale);
            using var attributes = new ObjectAttributes { LayerIndex = buildingLayer, Name = building.Name ?? building.OsmId };
            attributes.SetUserString("osm:id", building.OsmId);
            attributes.SetUserString("osm:name", building.Name ?? "");
            attributes.SetUserString("osm:levels", building.Levels?.ToString("R", CultureInfo.InvariantCulture) ?? "");
            attributes.SetUserString("osm:height_m", building.HeightM.ToString("R", CultureInfo.InvariantCulture));
            attributes.SetUserString("osm:use", building.Use ?? "");
            var storedId = Add(extrusion, attributes);
            var stored = doc.Objects.FindId(storedId);
            if (stored?.Geometry is not Extrusion observed || !observed.IsSolid || observed.ProfileCount != 1 + building.HolesM.Count ||
                stored.Attributes.GetUserString("osm:id") != building.OsmId) throw SiteHostMessages.Error("geometry", locale);
            using var solid = observed.ToBrep();
            using var volume = VolumeMassProperties.Compute(solid);
            static double Area(IReadOnlyList<SitePoint2D> polygon) => Math.Abs(polygon.Zip(polygon.Skip(1),
                (a, b) => a.X * b.Y - b.X * a.Y).Sum()) / 2;
            var expectedVolume = (Area(building.FootprintM) - building.HolesM.Sum(Area)) * building.HeightM * scale * scale * scale;
            if (volume is null || expectedVolume <= 0 || !double.IsFinite(volume.Volume) ||
                Math.Abs(Math.Abs(volume.Volume) - expectedVolume) > expectedVolume * 1e-6)
                throw SiteHostMessages.Error("geometry", locale);
        }
        var roadSurfaceCount = 0;
        var roadSurfaceLayer = roadOptions.Enabled && model.Roads.Count > 0 ? Layer(doc, "Site::Roads::Surface", Color.DimGray) : -1;
        foreach (var road in model.Roads)
        {
            token.ThrowIfCancellationRequested();
            var roadClass = string.Concat(road.RoadClass.Where(character => char.IsAsciiLetterOrDigit(character) || character == '_'));
            if (roadClass.Length == 0) roadClass = "unclassified";
            using var curve = Polyline(road.CenterlineM, scale, close: false);
            using var attributes = new ObjectAttributes { LayerIndex = Layer(doc, "Site::Roads::" + roadClass, Color.DimGray), Name = road.Name ?? "" };
            attributes.SetUserString("osm:highway", road.RoadClass);
            attributes.SetUserString("osm:width_m", road.WidthM.ToString("R", CultureInfo.InvariantCulture));
            Add(curve, attributes);
            if (roadOptions.Enabled)
            {
                var plan = RoadSurfacePlanner.Plan(road, roadOptions.ElevationM);
                using var surfaceAttributes = attributes.Duplicate();
                surfaceAttributes.LayerIndex = roadSurfaceLayer;
                surfaceAttributes.SetUserString("osm:width_m", plan.WidthM.ToString("R", CultureInfo.InvariantCulture));
                surfaceAttributes.SetUserString("osm:source_width_m", road.WidthM.ToString("R", CultureInfo.InvariantCulture));
                var surfaces = RoadSurfaces(plan, scale, doc.ModelAbsoluteTolerance, token);
                try
                {
                    foreach (var surface in surfaces)
                    {
                        var id = Add(surface, surfaceAttributes);
                        var observed = doc.Objects.FindId(id);
                        if (observed?.Geometry is not Brep actual || !GeometryBase.GeometryEquals(surface, actual) ||
                            observed.Attributes.GetUserString("osm:highway") != road.RoadClass ||
                            observed.Attributes.GetUserString("osm:width_m") != surfaceAttributes.GetUserString("osm:width_m"))
                            throw SiteHostMessages.Error("geometry", locale);
                        var box = actual.GetBoundingBox(true);
                        if (!box.IsValid || Math.Abs(box.Min.Z - plan.ElevationM * scale) > doc.ModelAbsoluteTolerance ||
                            Math.Abs(box.Max.Z - plan.ElevationM * scale) > doc.ModelAbsoluteTolerance)
                            throw SiteHostMessages.Error("geometry", locale);
                        roadSurfaceCount++;
                    }
                }
                finally { foreach (var surface in surfaces) surface.Dispose(); }
            }
        }
        Areas(model.WaterPolygons, waterLayer);
        Areas(model.ParkPolygons, parkLayer);
        token.ThrowIfCancellationRequested();
        transaction.Complete();
        return new(true, JsonSerializer.Serialize(new
        {
            buildingCount = model.Buildings.Count, roadCount = model.Roads.Count, roadSurfaceCount,
            waterCount = model.WaterPolygons.Count, parkCount = model.ParkPolygons.Count,
            model.MissingHeightFallbackCount, model.SkippedCount, model.SkippedReasons, model.Origin, model.RadiusM,
            boundsM = new { min = new[] { bounds.Min.X / scale, bounds.Min.Y / scale, bounds.Min.Z / scale },
                max = new[] { bounds.Max.X / scale, bounds.Max.Y / scale, bounds.Max.Z / scale } },
            attribution = "© OpenStreetMap contributors · https://www.openstreetmap.org/copyright"
        }, Json), CreatedIds: created);

        Guid Add(GeometryBase geometry, ObjectAttributes attributes)
        {
            token.ThrowIfCancellationRequested();
            if (!geometry.IsValid) throw SiteHostMessages.Error("geometry", locale);
            var id = doc.Objects.Add(geometry, attributes);
            var observed = doc.Objects.FindId(id);
            if (id == Guid.Empty || observed?.Geometry.IsValid != true || observed.Attributes.LayerIndex != attributes.LayerIndex)
                throw SiteHostMessages.Error("geometry", locale);
            created.Add(id); bounds.Union(geometry.GetBoundingBox(true));
            return id;
        }
        void Areas(IReadOnlyList<SitePolygon> polygons, int layerIndex)
        {
            foreach (var polygon in polygons)
            {
                token.ThrowIfCancellationRequested();
                var curves = new[] { polygon.OuterRingM }.Concat(polygon.HolesM).Select(points => Polyline(points, scale)).ToArray();
                Brep[]? faces = null;
                try
                {
                    faces = Brep.CreatePlanarBreps(curves, doc.ModelAbsoluteTolerance);
                    if (faces is not { Length: > 0 }) throw SiteHostMessages.Error("geometry", locale);
                    using var attributes = new ObjectAttributes { LayerIndex = layerIndex };
                    foreach (var face in faces) Add(face, attributes);
                }
                finally
                {
                    foreach (var curve in curves) curve.Dispose();
                    if (faces is not null) foreach (var face in faces) face.Dispose();
                }
            }
        }
    }

    private IReadOnlyList<SitePoint2D> ReadRing(Curve? curve, double scale)
    {
        if (curve is null || !curve.IsValid || !curve.IsClosed || !curve.TryGetPolyline(out var points) ||
            points.Any(point => Math.Abs(point.Z - points[0].Z) > 1e-6 * scale)) throw SiteHostMessages.Error("geometry", locale);
        return points.Select(point => new SitePoint2D(point.X / scale, point.Y / scale)).ToArray();
    }
    private static PolylineCurve Polyline(IReadOnlyList<SitePoint2D> points, double scale, bool close = true)
    {
        var vertices = points.Select(point => new Point3d(point.X * scale, point.Y * scale, 0)).ToList();
        if (close && vertices.Count != 0 && vertices[0] != vertices[^1]) vertices.Add(vertices[0]);
        return new PolylineCurve(vertices);
    }
    private double MetresToDocument(RhinoDoc doc)
    {
        var scale = RhinoMath.UnitScale(UnitSystem.Meters, doc.ModelUnitSystem);
        return doc.ModelUnitSystem is not (UnitSystem.None or UnitSystem.CustomUnits or UnitSystem.Unset) && double.IsFinite(scale) && scale > 0 ? scale : throw SiteHostMessages.Error("geometry", locale);
    }
    private int Layer(RhinoDoc doc, string path, Color color)
    {
        var index = doc.Layers.FindByFullPath(path, -1);
        if (index >= 0)
        {
            var existing = doc.Layers[index];
            return !existing.IsLocked && !existing.IsReference && !existing.IsReferenceParentLayer
                ? index : throw SiteHostMessages.Error("layer", locale);
        }
        var separator = path.LastIndexOf("::", StringComparison.Ordinal);
        var parentId = separator < 0 ? Guid.Empty : doc.Layers[Layer(doc, path[..separator], color)].Id;
        using var layer = new Layer { Name = separator < 0 ? path : path[(separator + 2)..], ParentLayerId = parentId, Color = color };
        index = doc.Layers.Add(layer);
        return index >= 0 ? index : throw SiteHostMessages.Error("layer", locale);
    }
    private static string Fingerprint(RhinoDoc doc, CancellationToken token)
    {
        var rows = new List<string> { JsonSerializer.Serialize(new { doc.RuntimeSerialNumber, doc.ModelUnitSystem,
            doc.ModelAbsoluteTolerance, doc.ModelRelativeTolerance, doc.ModelAngleToleranceRadians }, Json) };
        foreach (var obj in RhinoCadHost.Objects(doc).OrderBy(item => item.Id))
        {
            token.ThrowIfCancellationRequested();
            rows.Add(obj.Id + ":" + SyncSceneSnapshot.MemberFingerprint(obj));
        }
        rows.AddRange(doc.Layers.Where(item => !item.IsDeleted).OrderBy(item => item.Id).Select(SyncSceneSnapshot.Fingerprint));
        return SyncSceneSnapshot.Hash(string.Join("\n", rows));
    }
    private string Message(string key) => key.StartsWith("site.host.", StringComparison.Ordinal) ? SiteHostMessages.Text(key[10..], locale)
        : key.StartsWith("site.", StringComparison.Ordinal) ? SiteI18n.Text(key, locale) : HostMessages.Text(key, locale);
    private static ToolCallResult Result(bool success, object payload) => new(success, JsonSerializer.Serialize(payload, Json));
}
