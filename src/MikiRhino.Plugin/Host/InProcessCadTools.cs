using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim;
using MikiRhino.OpenBim.Localization;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Analysis;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Ifc;
using MikiRhino.Tools.Ifc.Localization;
using MikiRhino.Tools.Drawing;
using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Grasshopper;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Options;
using MikiRhino.Tools.Options.Localization;
using MikiRhino.Tools.Project;
using MikiRhino.Tools.Project.Localization;
using MikiRhino.Tools.Sync;
using MikiRhino.Tools.Site;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Toolkit;
using MikiRhino.Tools.Toolkit.Localization;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Dispatches canonical core tools directly to RhinoCommon on the UI thread.</summary>
public sealed class InProcessCadTools(RhinoCadHost host, RhinoPreviewConduit preview, string locale = "en") : IToolRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IReadOnlyList<ToolDescriptor> _tools = InProcessToolDefinitions.ForLocale(locale)
        .Concat(OpenBimToolDefinitions.ForLocale(locale))
        .Concat(ProjectAndRenderToolDefinitions.ForLocale(locale))
        .Concat(DrawingToolDefinitions.ForLocale(locale))
        .Concat(SyncToolDefinitions.ForLocale(locale))
        .Concat(GrasshopperToolDefinitions.ForLocale(locale))
        .Concat(SiteToolDefinitions.ForLocale(locale))
        .Concat(OptionsToolDefinitions.ForLocale(locale))
        .Concat(AnalysisToolDefinitions.ForLocale(locale))
        .Concat(ToolkitToolDefinitions.ForLocale(locale))
        .ToArray();
    private readonly SyncToolsAdapter _sync = new(host, preview, locale);
    private readonly IfcToolsAdapter _ifc = new(host, locale);
    private readonly SiteToolsAdapter _site = new(host, preview, locale);
    private readonly ToolkitToolsAdapter _toolkit = new(host, preview, locale);
    internal OptionsToolsAdapter Options { get; } = new(host, preview, locale);

    public IReadOnlyList<ToolDescriptor> ListTools() => _ifc.Available
        ? _tools.Concat(IfcToolDefinitions.ForLocale(locale)).ToArray() : _tools;

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        var ownedArguments = arguments.Clone();
        if (name == "gh_tidy_and_explain")
            return ExecuteOnUiThread(() =>
            {
                var descriptor = _tools.Single(tool => tool.Name == name);
                if (!ToolArgumentValidator.IsValid(ownedArguments, descriptor.Parameters)) throw HostMessages.Error("host.invalidArguments", locale);
                return new GrasshopperToolsAdapter(host, locale).Invoke(name, ownedArguments, context.CancellationToken);
            }, context, preserveCompletedResult: true);
        if (name == "openbim_export_ifc")
            return _ifc.ExportAsync(ownedArguments, operation => ExecuteOnUiThread(operation, context, preserveCompletedResult: true), context.CancellationToken);
        if (name == "site_fetch_osm") return _site.ImportAsync(ownedArguments, context);
        if (name is "analysis_solar_hours" or "analysis_view_quality" or "parametric_goal_seek")
            return ExecuteOnUiThread(() =>
            {
                var descriptor = _tools.Single(tool => tool.Name == name);
                if (!ToolArgumentValidator.IsValid(ownedArguments, descriptor.Parameters)) throw HostMessages.Error("host.invalidArguments", locale);
                return new AnalysisToolsAdapter(host, preview, Options, locale).Invoke(name, ownedArguments, context.CancellationToken);
            }, context, preserveCompletedResult: true);
        return ExecuteOnUiThread(() =>
        {
            var descriptor = _tools.SingleOrDefault(tool => tool.Name == name)
                ?? throw HostMessages.Error("host.invalidArguments", locale);
            if (name is "gh_inspect_graph" or "gh_set_parameters" or "gh_patch_script_component" or "gh_build_graph" or "gh_patch_graph" or "gh_bake_outputs")
                return new GrasshopperToolsAdapter(host, locale).Invoke(name, ownedArguments, context.CancellationToken);
            if (name is "options_present" or "options_preview" or "options_commit" or "options_discard")
                return Options.Invoke(name, ownedArguments, context.CancellationToken);
            if (!ToolArgumentValidator.IsValid(ownedArguments, descriptor.Parameters)) throw HostMessages.Error("host.invalidArguments", locale);
            if (name.StartsWith("toolkit_", StringComparison.Ordinal)) return _toolkit.Invoke(name, ownedArguments, context.CancellationToken);
            if (name is "project_link_files" or "project_query_linked_files" or "project_brain_initialize" or "project_brain_add_documents" or "project_brain_record" or "project_brain_query" or "project_brain_verify" or "render_apply_viewport_style" or "render_assign_pbr_material" or "render_capture_views")
                return new ProjectAndRenderToolsAdapter(host, locale).Invoke(name, ownedArguments, context.CancellationToken);
            return Dispatch(name, ownedArguments, context.CancellationToken);
        }, context, preserveCompletedResult: name.StartsWith("toolkit_", StringComparison.Ordinal) || name is "options_present" or "options_preview" or "options_commit" or "options_discard" or "openbim_apply" or "project_link_files" or "project_brain_initialize" or "project_brain_add_documents" or "project_brain_record" or "render_apply_viewport_style" or "render_assign_pbr_material" or "render_capture_views" or "drawing_export_pdf" or "drawing_create_section_cut" or "drawing_create_section" or "drawing_generate_make2d" or "drawing_compose_layout" or "drawing_create_layout" or "drawing_add_dimensions" or "gh_inspect_graph" or "gh_set_parameters" or "gh_patch_script_component" or "gh_build_graph" or "gh_patch_graph" or "gh_bake_outputs");
    }

    public Task<ToolCallResult> InvokePythonSkillAsync(PythonSkillDispatch skill, JsonElement arguments, ToolExecutionContext context,
        bool previewOnly = false, IReadOnlyList<Guid>? replacementIds = null, string? expectedScriptHash = null)
    {
        var ownedArguments = arguments.Clone();
        return ExecuteOnUiThread(() => new RhinoPythonRunner(host, locale, preview)
            .ExecuteSkill(skill, ownedArguments, context.CancellationToken, previewOnly, replacementIds, expectedScriptHash), context, preserveCompletedResult: true);
    }

    public Task<ToolCallResult> InvokeGrasshopperSkillAsync(SkillDefinition skill, JsonElement arguments, ToolExecutionContext context)
    {
        var ownedArguments = arguments.Clone();
        return ExecuteOnUiThread(() => new GrasshopperToolsAdapter(host, locale)
            .InvokeSkill(skill, ownedArguments, context.CancellationToken), context, preserveCompletedResult: true);
    }

    private Task<ToolCallResult> ExecuteOnUiThread(Func<ToolCallResult> invoke, ToolExecutionContext context, bool preserveCompletedResult = false)
    {
        var completion = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Execute()
        {
            try
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (context.DocumentSerial != host.DocumentSerial) throw HostMessages.Error("host.documentChanged", locale);
                host.BoundDocument();
                var result = invoke();
                if (!preserveCompletedResult) context.CancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(result);
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(context.CancellationToken); }
            catch (Exception exception)
            {
                var key = exception.Data["i18nKey"] as string ?? "host.toolFailed";
                completion.TrySetResult(new(false, JsonSerializer.Serialize(new
                {
                    error = key.StartsWith("toolkit.", StringComparison.Ordinal) ? ToolkitI18n.Text(key, locale)
                        : key.StartsWith("options.", StringComparison.Ordinal) ? OptionsI18n.Text(key, locale)
                        : key.StartsWith("analysis.", StringComparison.Ordinal) ? AnalysisI18n.Text(key, locale)
                        : key.StartsWith("drawing.", StringComparison.Ordinal) ? DrawingI18n.Text(key, locale)
                        : key.StartsWith("gh.", StringComparison.Ordinal) ? GhI18n.Text(key, locale)
                        : key.StartsWith("openbim.", StringComparison.Ordinal) ? OpenBimI18n.Text(key, locale)
                        : key.StartsWith("ifc.", StringComparison.Ordinal) ? IfcI18n.Text(key, locale)
                        : key.StartsWith("project.", StringComparison.Ordinal) ? ProjectRenderI18n.Text(key, locale)
                        : key.StartsWith("site.host.", StringComparison.Ordinal) ? SiteHostMessages.Text(key[10..], locale)
                        : key.StartsWith("site.", StringComparison.Ordinal) ? SiteI18n.Text(key, locale)
                        : HostMessages.Text(key, locale),
                    elementId = exception.Data["elementId"],
                    i18nKey = key,
                    recoveryPath = exception.Data["recoveryPath"], temporaryPath = exception.Data["temporaryPath"],
                    filePublished = exception.Data["filePublished"], cadUndoable = exception.Data["cadUndoable"]
                }, JsonOptions)));
            }
        }
        if (RhinoApp.InvokeRequired) RhinoApp.InvokeOnUiThread((Action)Execute);
        else Execute();
        return completion.Task;
    }

    private ToolCallResult Dispatch(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        object payload;
        switch (name)
        {
            case "site_analyze_context": return _site.Analyze(arguments, cancellationToken);
            case "openbim_catalog":
            case "openbim_apply":
            case "openbim_inspect":
            case "openbim_review_spatial": return new OpenBimToolsAdapter(host, preview, locale).Invoke(name, arguments, cancellationToken);
            case "get_scene_summary": payload = host.GetSnapshot(); break;
            case "list_layers": payload = host.ListLayers(); break;
            case "list_objects": payload = host.ListObjects(); break;
            case "get_selected_objects": payload = host.ListObjects(true); break;
            case "inspect_geometry": payload = host.InspectGeometry(Guid.Parse(arguments.GetProperty("objectId").GetString()!)); break;
            case "select_objects":
                var selected = ObjectIds(arguments);
                host.SelectObjects(selected);
                payload = new { selectedObjectIds = selected };
                break;
            case "highlight_objects":
                var highlighted = ObjectIds(arguments);
                preview.HighlightObjects(highlighted);
                payload = new { highlightedObjectIds = highlighted };
                break;
            case "capture_viewport":
                return new(true, JsonSerializer.Serialize(new { mediaType = "image/png" }, JsonOptions),
                    host.CaptureViewportBase64(arguments.TryGetProperty("width", out var w) ? w.GetInt32() : 1280,
                        arguments.TryGetProperty("height", out var h) ? h.GetInt32() : 720));
            case "run_python_script": return new RhinoPythonRunner(host, locale, preview).Execute(arguments.GetProperty("code").GetString()!, cancellationToken);
            case "drawing_add_dimensions":
            case "drawing_create_section":
            case "drawing_create_layout":
            case "drawing_create_section_cut":
            case "drawing_generate_make2d":
            case "drawing_compose_layout":
            case "drawing_export_pdf": return new DrawingToolsAdapter(host, locale).Invoke(name, arguments, cancellationToken);
            case "sync_audit_scene":
            case "sync_plan_cleanup":
            case "sync_apply_cleanup":
            case "sync_compute_gfa":
            case "sync_compute_wwr": return _sync.Invoke(name, arguments, cancellationToken);
            default: throw HostMessages.Error("host.invalidArguments", locale);
        }
        return new(true, JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static Guid[] ObjectIds(JsonElement arguments) => arguments.GetProperty("objectIds").EnumerateArray()
        .Select(value => Guid.Parse(value.GetString()!)).ToArray();
}
