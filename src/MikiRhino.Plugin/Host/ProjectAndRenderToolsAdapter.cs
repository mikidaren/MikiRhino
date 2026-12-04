using System.Drawing.Imaging;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Localization;
using MikiRhino.Tools.Project.Models;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed partial class ProjectAndRenderToolsAdapter(RhinoCadHost host, string locale)
{
    internal ToolCallResult Invoke(string name, JsonElement args, CancellationToken token)
    {
        var doc = host.BoundDocument();
        try
        {
            string Root() => Path.GetDirectoryName(doc.Path) is { Length: > 0 } root && Path.IsPathFullyQualified(root)
                ? root : throw new InvalidDataException("project.invalidPath");
            if (name == "render_assign_pbr_material") return AssignPbr(doc, args, token);
            token.ThrowIfCancellationRequested();
            if (name == "project_brain_verify") return VerifyBrain(doc, args, token);
            object result = name switch
            {
                "project_brain_initialize" => ProjectBrainStore.Initialize(doc.Path, BrainDocuments(args)),
                "project_brain_add_documents" => ProjectBrainStore.AddDocuments(doc.Path, BrainId(args),
                    args.GetProperty("expectedRevision").GetInt32(), BrainDocuments(args)),
                "project_brain_record" => ProjectBrainStore.Record(doc.Path, BrainId(args),
                    args.GetProperty("expectedRevision").GetInt32(), new ProjectBrainDraft(
                        args.GetProperty("key").GetString()!, Enum.Parse<ProjectKnowledgeKind>(args.GetProperty("kind").GetString()!),
                        args.GetProperty("label").GetString()!, args.GetProperty("value").GetString()!,
                        args.TryGetProperty("unit", out var unit) ? unit.GetString()! : "",
                        args.GetProperty("source").GetString()!, args.GetProperty("scope").GetString() == "document",
                        args.TryGetProperty("supersedes", out var prior) ? prior.EnumerateArray().Select(x => x.GetGuid()).ToArray() : [])
                    {
                        Constraint = args.TryGetProperty("constraint", out var constraint) ?
                            constraint.Deserialize<ProjectNumericConstraint>(LinkedContextBudgeter.Json) : null
                    }),
                "project_brain_query" => (object?)ProjectBrainStore.Query(doc.Path,
                    args.TryGetProperty("query", out var query) ? query.GetString()! : "",
                    Number(args, "maxEntries", 24), Number(args, "maxBytes", 8192)) ?? new { available = false },
                "project_link_files" => Link(Root(), args),
                "project_query_linked_files" => Query(Root(), args, token),
                "render_apply_viewport_style" => Apply(doc, args, token),
                "render_capture_views" => Capture(doc, Root(), args, token),
                _ => throw new InvalidDataException("project.invalidArguments")
            };
            return new(true, JsonSerializer.Serialize(result, LinkedContextBudgeter.Json));
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex.Data["i18nKey"] == null)
        {
            var key = ex.Message.StartsWith("project.", StringComparison.Ordinal) ? ex.Message : "project.failed";
            return new(false, JsonSerializer.Serialize(new { error = ProjectRenderI18n.Text(key, locale), i18nKey = key,
                published = ex.Data["published"], retained = ex.Data["retained"] }, LinkedContextBudgeter.Json));
        }
    }

    private ToolCallResult VerifyBrain(RhinoDoc doc, JsonElement args, CancellationToken token)
    {
        var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
        if (args.TryGetProperty("metrics", out var supplied))
            foreach (var metric in supplied.EnumerateObject())
                if (!metrics.TryAdd(metric.Name, metric.Value.GetDouble()))
                    throw new InvalidDataException("project.brainInvalidMetric");
        var nativeHeight = args.TryGetProperty("objectIds", out var objects);
        if (nativeHeight)
        {
            if (metrics.ContainsKey("max_height_m") || doc.ModelUnitSystem is UnitSystem.None or UnitSystem.Unset or UnitSystem.CustomUnits)
                throw new InvalidDataException("project.brainInvalidMetric");
            var scale = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Meters);
            var bounds = BoundingBox.Empty;
            foreach (var id in objects.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                var obj = doc.Objects.FindId(id.GetGuid());
                if (obj is null || obj.IsDeleted || !obj.Geometry.IsValid)
                    throw new InvalidDataException("project.brainInvalidMetric");
                var box = obj.Geometry.GetBoundingBox(true);
                if (!box.IsValid) throw new InvalidDataException("project.brainInvalidMetric");
                bounds.Union(box);
            }
            var height = (bounds.Max.Z - bounds.Min.Z) * scale;
            if (!bounds.IsValid || !double.IsFinite(scale) || scale <= 0 || !double.IsFinite(height))
                throw new InvalidDataException("project.brainInvalidMetric");
            metrics.Add("max_height_m", height);
        }
        token.ThrowIfCancellationRequested();
        var report = ProjectBrainStore.Verify(doc.Path, metrics, locale, nativeHeight);
        return new(report.CanAccept, JsonSerializer.Serialize(report, LinkedContextBudgeter.Json));
    }

    private static string[] BrainDocuments(JsonElement args) => args.TryGetProperty("documents", out var documents)
        ? documents.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
    private static Guid BrainId(JsonElement args) => args.GetProperty("projectId").GetGuid();

    private static object Link(string root, JsonElement args)
    {
        var id = args.GetProperty("id").GetString()!;
        var store = new ProjectManifestStore(root);
        var remove = args.GetProperty("action").GetString() == "remove";
        var updated = store.Update(m =>
        {
            if (remove)
            {
                var remaining = m.Links.Where(l => !l.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (remaining.Length == m.Links.Length) throw new InvalidDataException("project.invalidManifest");
                return m with { Links = remaining };
            }
            if (!args.TryGetProperty("relativePath", out var path) || !args.TryGetProperty("kind", out var kind))
                throw new InvalidDataException("project.invalidManifest");
            var relative = path.GetString()!.Replace('\\', '/');
            if (!File.Exists(ProjectPath.Resolve(root, relative))) throw new InvalidDataException("project.readFailed");
            return m with { Links = [..m.Links, new(id, relative, Enum.Parse<LinkKind>(kind.GetString()!),
                args.TryGetProperty("roleNote", out var note) ? note.GetString()! : "", DateTimeOffset.UtcNow)] };
        });
        return new { id, removed = remove, linkCount = updated.Links.Length };
    }

    private static LinkedContext Query(string root, JsonElement args, CancellationToken token) =>
        LinkedContextBudgeter.Collect(new ProjectManifestStore(root).Load().Links, link =>
        {
            token.ThrowIfCancellationRequested();
            using var model = File3dm.Read(ProjectPath.Resolve(root, link.RelativePath)) ?? throw new IOException("project.readFailed");
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var obj in model.Objects)
            {
                token.ThrowIfCancellationRequested();
                var type = obj.Geometry.ObjectType.ToString();
                counts[type] = counts.GetValueOrDefault(type) + 1;
            }
            var box = model.Objects.GetBoundingBox();
            return new(link.RelativePath, model.Settings.ModelUnitSystem.ToString(), model.AllLayers.Count, counts,
                box.IsValid ? [box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z] : null);
        }, Number(args, "maxEntries", 8), Number(args, "maxBytes", 8192));

    private object Apply(RhinoDoc doc, JsonElement args, CancellationToken token)
    {
        var viewport = ModelView(doc).ActiveViewport;
        var request = RenderViewRequest.Read(args);
        var hasStyle = request.Style is not null;
        var hasCamera = request.Camera is not null;
        var label = ProjectRenderI18n.Text("render_apply_viewport_style", locale);
        using var transaction = host.BeginTransaction(label);
        AddViewportUndo(doc, viewport, label);
        if (hasStyle)
        {
            var preset = RenderPresetCatalog.Styles.Single(s => s.Id == request.Style);
            var mode = DisplayModeDescription.GetDisplayModes().SingleOrDefault(m => m.EnglishName == preset.DisplayMode)
                ?? throw InvalidCapture();
            viewport.DisplayMode = mode;
            if (viewport.DisplayMode.Id != mode.Id) throw InvalidCapture();
        }
        if (hasCamera) SetCamera(doc, viewport, request.Camera!);
        var location = request.Location is { } l ? new Point3d(l.X, l.Y, l.Z) : viewport.CameraLocation;
        var target = request.Target is { } t ? new Point3d(t.X, t.Y, t.Z) : viewport.CameraTarget;
        if (request.Location is not null || request.Target is not null || request.LensMm.HasValue)
        {
            var distance = location.DistanceTo(target);
            if (!location.IsValid || !target.IsValid || !double.IsFinite(distance) || distance <= doc.ModelAbsoluteTolerance)
                throw InvalidCapture();
            if (request.LensMm is { } lens)
            {
                if (!viewport.ChangeToPerspectiveProjection(true, lens)) throw InvalidCapture();
                viewport.Camera35mmLensLength = lens;
            }
            viewport.SetCameraLocations(target, location);
            var direction = target - location;
            direction.Unitize();
            var up = Math.Abs(direction.Z) > 0.99 ? Vector3d.YAxis : Vector3d.ZAxis;
            viewport.CameraUp = up;
            var tolerance = Math.Max(doc.ModelAbsoluteTolerance, 1e-7);
            if (viewport.CameraLocation.DistanceTo(location) > tolerance || viewport.CameraTarget.DistanceTo(target) > tolerance ||
                request.LensMm is { } expected && Math.Abs(viewport.Camera35mmLensLength - expected) > 1e-6)
                throw InvalidCapture();
        }
        token.ThrowIfCancellationRequested();
        if (request.SaveNamedView is { } named)
        {
            // NamedViewTable.Add replaces an existing view with the same name atomically.
            if (doc.NamedViews.Add(named, viewport.Id) < 0) throw InvalidCapture();
            var index = doc.NamedViews.FindByName(named);
            if (index < 0) throw InvalidCapture();
            using var observed = doc.NamedViews[index];
            using var projection = observed.Viewport;
            if (projection.CameraLocation.DistanceTo(viewport.CameraLocation) > doc.ModelAbsoluteTolerance ||
                projection.TargetPoint.DistanceTo(viewport.CameraTarget) > doc.ModelAbsoluteTolerance) throw InvalidCapture();
        }
        var result = new { displayMode = viewport.DisplayMode.EnglishName, viewportId = viewport.Id,
            location = Coords(viewport.CameraLocation), target = Coords(viewport.CameraTarget),
            lensMm = viewport.Camera35mmLensLength, savedNamedView = request.SaveNamedView };
        token.ThrowIfCancellationRequested();
        transaction.Complete();
        return result;
    }

    private static double[] Coords(Point3d point) => [point.X, point.Y, point.Z];

    private sealed class ViewState(RhinoViewport viewport) : IDisposable
    {
        private readonly ViewportInfo projection = new(viewport);
        private readonly Point3d target = viewport.CameraTarget;
        private readonly DisplayModeDescription mode = viewport.DisplayMode;
        public void Restore(RhinoViewport view)
        {
            if (!view.SetViewProjection(projection, false)) throw new InvalidOperationException("project.restoreFailed");
            view.SetCameraTarget(target, false);
            view.DisplayMode = mode;
        }
        public void Dispose() => projection.Dispose();
    }

    private static void AddViewportUndo(RhinoDoc doc, RhinoViewport viewport, string label)
    {
        var state = new ViewState(viewport);
        var id = viewport.Id;
        if (!doc.AddCustomUndoEvent(label, (_, e) =>
        {
            using (state)
            {
                var view = e.Document.Views.Find(id);
                if (view == null) return; // The user closed this view.
                AddViewportUndo(e.Document, view.MainViewport, label);
                state.Restore(view.MainViewport);
                view.Redraw();
            }
        }))
        {
            state.Dispose();
            throw new InvalidOperationException("project.restoreFailed");
        }
    }

    private static RhinoView ModelView(RhinoDoc doc) =>
        doc.Views.ActiveView is { } view && view is not RhinoPageView ? view : throw InvalidCapture();

    private static void SetCamera(RhinoDoc doc, RhinoViewport vp, string name)
    {
        if (name == "active") return;
        var camera = RenderPresetCatalog.Cameras.SingleOrDefault(c => c.Id == name);
        if (camera == null)
        {
            var index = doc.NamedViews.FindByName(name);
            if (index < 0) throw InvalidCapture();
            using var named = doc.NamedViews[index];
            using var projection = named.Viewport;
            if (!vp.SetViewProjection(projection, true)) throw InvalidCapture();
            if (projection.TargetPoint.IsValid) vp.SetCameraTarget(projection.TargetPoint, false);
            return;
        }
        var target = vp.CameraTarget;
        var distance = vp.CameraLocation.DistanceTo(target);
        if (!target.IsValid || !double.IsFinite(distance) || distance <= 0) throw InvalidCapture();
        var offset = new Vector3d(camera.X, camera.Y, camera.Z);
        offset.Unitize();
        if (!(camera.Perspective ? vp.ChangeToPerspectiveProjection(true, 50) : vp.ChangeToParallelProjection(true))) throw InvalidCapture();
        vp.SetCameraLocations(target, target + distance * offset);
        vp.CameraUp = camera.Id == "top-plan" ? Vector3d.YAxis : Vector3d.ZAxis;
    }

    private static object Capture(RhinoDoc doc, string root, JsonElement args, CancellationToken token)
    {
        var view = ModelView(doc);
        var plan = new RenderCapturePlan(args.GetProperty("outputDirectory").GetString()!, args.GetProperty("filePrefix").GetString()!,
            Number(args, "width", 1280), Number(args, "height", 720), args.TryGetProperty("overwrite", out var overwrite) && overwrite.GetBoolean(),
            args.GetProperty("views").EnumerateArray().Select(v => v.GetString()!).ToArray());
        var paths = RenderPresetCatalog.OutputPaths(root, plan);
        var batch = new PngCaptureBatch(root, paths, plan.Overwrite);
        var viewport = view.ActiveViewport;
        using var original = new ViewState(viewport);
        var files = batch.Run(() =>
        {
            try
            {
                for (var index = 0; index < plan.Views.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    original.Restore(viewport);
                    SetCamera(doc, viewport, plan.Views[index]);
                    view.Redraw();
                    var capture = new ViewCapture { Width = plan.Width, Height = plan.Height };
                    using var image = capture.CaptureToBitmap(view) ?? throw InvalidCapture();
                    if (image.Width != plan.Width || image.Height != plan.Height) throw InvalidCapture();
                    batch.Stage(index, stream => image.Save(stream, ImageFormat.Png));
                }
            }
            finally { original.Restore(viewport); view.Redraw(); }
        }, token);
        return new { files };
    }

    private static int Number(JsonElement args, string key, int fallback) =>
        args.TryGetProperty(key, out var n) ? n.GetInt32() : fallback;
    private static InvalidDataException InvalidCapture() => new("project.invalidCapture");
}
