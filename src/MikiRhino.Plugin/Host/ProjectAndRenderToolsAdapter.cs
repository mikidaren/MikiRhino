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

internal sealed class ProjectAndRenderToolsAdapter(RhinoCadHost host, string locale)
{
    internal ToolCallResult Invoke(string name, JsonElement args, CancellationToken token)
    {
        var doc = host.BoundDocument();
        try
        {
            string Root() => Path.GetDirectoryName(doc.Path) is { Length: > 0 } root && Path.IsPathFullyQualified(root)
                ? root : throw new InvalidDataException("project.invalidPath");
            object result = name switch
            {
                "project_link_files" => Link(Root(), args),
                "project_query_linked_files" => Query(Root(), args, token),
                "render_apply_viewport_style" => Apply(doc, args),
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

    private object Apply(RhinoDoc doc, JsonElement args)
    {
        var viewport = ModelView(doc).ActiveViewport;
        var hasStyle = args.TryGetProperty("style", out var style);
        var hasCamera = args.TryGetProperty("camera", out var camera);
        if (!hasStyle && !hasCamera) throw InvalidCapture();
        var label = ProjectRenderI18n.Text("render_apply_viewport_style", locale);
        using var transaction = host.BeginTransaction(label);
        AddViewportUndo(doc, viewport, label);
        if (hasStyle)
        {
            var preset = RenderPresetCatalog.Styles.Single(s => s.Id == style.GetString());
            var mode = DisplayModeDescription.GetDisplayModes().SingleOrDefault(m => m.EnglishName == preset.DisplayMode)
                ?? throw InvalidCapture();
            viewport.DisplayMode = mode;
            if (viewport.DisplayMode.Id != mode.Id) throw InvalidCapture();
        }
        if (hasCamera) SetCamera(doc, viewport, camera.GetString()!);
        var result = new { displayMode = viewport.DisplayMode.EnglishName, viewportId = viewport.Id,
            location = Coords(viewport.CameraLocation), target = Coords(viewport.CameraTarget) };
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
