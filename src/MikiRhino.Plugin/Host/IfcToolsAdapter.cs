using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim.Engines;
using MikiRhino.Tools.Ifc;
using MikiRhino.Tools.Ifc.Engines;
using MikiRhino.Tools.Ifc.Localization;
using MikiRhino.Tools.Ifc.Models;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Snapshots and publishes on the UI thread; the isolated worker never owns a Rhino Undo transaction.</summary>
internal sealed class IfcToolsAdapter(RhinoCadHost host, string locale)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal bool Available
    {
        get
        {
            try { return IfcProvenanceValidator.Validate(IfcRuntimeLocator.Locate()).Validated; }
            catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException) { return false; }
        }
    }

    internal async Task<ToolCallResult> ExportAsync(JsonElement arguments,
        Func<Func<ToolCallResult>, Task<ToolCallResult>> onUiThread, CancellationToken token)
    {
        Work? work = null;
        ToolCallResult result = new(false, "{}");
        var cancelled = false;
        try
        {
            result = await onUiThread(() =>
            {
                work = Prepare(arguments, token);
                return new(true, "{}");
            }).ConfigureAwait(false);
            if (result.Success && work is not null)
            {
                var readback = await IfcWorkerRunner.RunAsync(work.Plan, token).ConfigureAwait(false);
                result = await onUiThread(() =>
                {
                    var doc = host.BoundDocument();
                    RequireClosedUndo(doc);
                    var current = OpenBimToolsAdapter.ReadSynchronizedProject(doc, locale);
                    if (ProjectEngine.ComputeCanonicalFingerprint(current) != work.Fingerprint)
                        throw IfcI18n.Error("ifc.semanticFailed", locale);
                    var runtime = IfcProvenanceValidator.Validate(work.Plan.RuntimeRoot);
                    if (!runtime.Validated || runtime.ManifestSha256 != work.Plan.ManifestSha256)
                        throw IfcI18n.Error("ifc.runtimeInvalid", locale);
                    var artifact = IfcExportGuard.Publish(work.Plan, readback.IfcSha256!, token);
                    return new(true, JsonSerializer.Serialize(new { artifact, readback }, Json));
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { cancelled = true; }
        catch (Exception exception)
        {
            var key = exception.Data["i18nKey"] as string ?? "ifc.workerFailed";
            result = new(false, JsonSerializer.Serialize(new { error = IfcI18n.Text(key, locale), i18nKey = key }, Json));
        }
        var cleaned = work?.Cleanup() ?? true;
        if (!cleaned)
            return new(false, JsonSerializer.Serialize(new { error = IfcI18n.Text("ifc.cleanupFailed", locale),
                i18nKey = "ifc.cleanupFailed", exportResult = JsonSerializer.Deserialize<JsonElement>(result.ContentText) }, Json));
        if (cancelled) throw new OperationCanceledException(token);
        return result;
    }

    private Work Prepare(JsonElement arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ToolArgumentValidator.IsValid(arguments, IfcToolDefinitions.ForLocale(locale)[0].Parameters))
            throw IfcI18n.Error("ifc.invalidPath", locale);
        var runtime = IfcProvenanceValidator.Validate(IfcRuntimeLocator.Locate());
        if (!runtime.Validated) throw IfcI18n.Error(runtime.DiagnosticKey, locale);
        var doc = host.BoundDocument();
        RequireClosedUndo(doc);
        var project = OpenBimToolsAdapter.ReadSynchronizedProject(doc, locale);
        var path = IfcExportGuard.ValidatePath(arguments.GetProperty("path").GetString()!);
        var overwrite = arguments.TryGetProperty("overwrite", out var approved) && approved.GetBoolean();
        if (File.Exists(path) && !overwrite) throw IfcI18n.Error("ifc.overwriteDenied", locale);
        var workspace = Path.Combine(Path.GetTempPath(), "miki-ifc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            var projectPath = Path.Combine(workspace, "project.json");
            var workerPath = Path.Combine(workspace, "worker.py");
            File.WriteAllBytes(projectPath, JsonSerializer.SerializeToUtf8Bytes(new { project,
                toleranceM = doc.ModelAbsoluteTolerance * RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Meters) }, ProjectEngine.Json));
            using (var script = typeof(IfcWorkerRunner).Assembly.GetManifestResourceStream("MikiRhino.IfcWorker.py")
                ?? throw IfcI18n.Error("ifc.workerFailed", locale))
            using (var output = new FileStream(workerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) script.CopyTo(output);
            return new(workspace, IfcExportGuard.CreatePlan(runtime, path, projectPath, workerPath, overwrite),
                ProjectEngine.ComputeCanonicalFingerprint(project));
        }
        catch
        {
            Directory.Delete(workspace, true);
            throw;
        }
    }

    private static void RequireClosedUndo(RhinoDoc doc)
    {
        if (doc.CurrentUndoRecordSerialNumber != 0) throw IfcI18n.Error("ifc.undoOpen");
    }

    private sealed record Work(string Workspace, IfcExportPlan Plan, string Fingerprint)
    {
        public bool Cleanup()
        {
            var success = true;
            try { File.Delete(Plan.TemporaryIfcPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { success = false; }
            try { Directory.Delete(Workspace, true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { success = false; }
            return success;
        }
    }
}
