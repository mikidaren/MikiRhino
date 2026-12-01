using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;
using Rhino.Geometry;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private GhWorkbenchState? _workbench;
    private string? _workbenchRevision;
    private bool _tidySnapshotIssued;
    private bool _workbenchHudActive;
    private readonly ConcurrentDictionary<Task, byte> _workbenchTasks = new();
    private static readonly JsonSerializerOptions WorkbenchJson = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };

    private Task TrackWorkbench(Task task)
    {
        _workbenchTasks.TryAdd(task, 0);
        _ = task.ContinueWith(completed => _workbenchTasks.TryRemove(completed, out _),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private async Task InspectWorkbenchAsync(GhInspectWorkbenchRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            await UiThread.Run(() =>
            {
                RequireIdle();
                var serial = RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0;
                if (request.DocumentId is not null && request.DocumentId != serial.ToString(CultureInfo.InvariantCulture))
                    throw HostMessages.Error("host.documentChanged", _settings.Locale);
                if (serial == 0) { SetWorkbench(GhWorkbenchState.Unavailable("0")); return; }
                RequireHost().MonitorPreview(PreviewInvalidated);
                _parameters?.Clear(); _preview?.Clear();
                RefreshWorkbench(secrets, expectedRuntimeId: request.GhDocumentId);
            }).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private void SetWorkbench(GhWorkbenchState state)
    {
        _workbench = state;
        if (!state.Available) _workbenchRevision = null;
        Emit(new GhWorkbenchUpdatedEvent(state));
        if (_preview is null || _host?.DocumentSerial != RhinoDoc.ActiveDoc?.RuntimeSerialNumber) { _workbenchHudActive = false; return; }
        if (state.PreviewOnly)
        {
            var label = GhWorkbenchProjection.PreviewBanner(state, _settings.Locale);
            _preview.SetBanner(label);
            var bounds = _preview.GetPreviewBounds();
            if (bounds.IsValid)
            {
                var scale = RhinoMath.UnitScale(_host!.BoundDocument().ModelUnitSystem, UnitSystem.Meters);
                var center = bounds.Center * scale;
                _preview.SetCallouts([new(null, new(center.X, center.Y, center.Z), label,
                    state.Metrics?.ErrorCount > 0 ? HudSeverity.Error : state.Metrics?.WarningCount > 0 ? HudSeverity.Warning : HudSeverity.Info)]);
            }
            _workbenchHudActive = true;
        }
        else if (_workbenchHudActive) { _preview.SetBanner(null); _preview.SetCallouts([]); _workbenchHudActive = false; }
    }

    private void RefreshWorkbench(IReadOnlyList<string> secrets, ParameterControlsEvent? issued = null, string? expectedRuntimeId = null)
    {
        if (_disposed || _host is null || _invalidated || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != _host.DocumentSerial) return;
        var serial = _host.DocumentSerial.ToString(CultureInfo.InvariantCulture);
        try
        {
            var snapshot = new GrasshopperToolsAdapter(_host, _settings.Locale).ReadWorkbench(expectedRuntimeId);
            var card = issued ?? _parameters?.ObserveWorkbench(snapshot);
            var state = GhWorkbenchProjection.Create(snapshot.Graph, serial, card, snapshot.Stages, snapshot.BakeTargets,
                snapshot.GfaM2, snapshot.WwrPct, secrets, _settings.Locale);
            _workbenchRevision = snapshot.Revision;
            _tidySnapshotIssued = true;
            if (state.ControlsCard is not null) Emit(state.ControlsCard);
            SetWorkbench(state);
        }
        catch (InvalidOperationException error) when (error.Data["i18nKey"] as string is "gh.notLoaded" or "gh.noDocument")
        { SetWorkbench(GhWorkbenchState.Unavailable(serial)); }
    }

    private async Task PublishWorkbenchAsync(uint serial, ParameterControlsEvent? card = null)
    {
        var secrets = await HistorySecretsAsync().ConfigureAwait(false);
        await UiThread.Run(() =>
        {
            if (_host?.DocumentSerial != serial || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != serial) return;
            RefreshWorkbench(secrets, card);
        }).ConfigureAwait(false);
    }

    private GrasshopperToolsAdapter.WorkbenchSnapshot RequireWorkbenchTarget(string runtimeId, bool requireCommitted = false)
    {
        var host = RequireHost(); host.RequirePreviewUnchanged();
        var snapshot = new GrasshopperToolsAdapter(host, _settings.Locale).ReadWorkbench(runtimeId);
        GhWorkbenchProjection.RequireCurrent(_workbench, host.DocumentSerial.ToString(CultureInfo.InvariantCulture), runtimeId,
            _workbenchRevision, snapshot.Revision, requireCommitted, _settings.Locale);
        return snapshot;
    }

    private async Task DiagnoseWorkbenchAsync(GhDiagnoseNodeRequest request)
    {
        var secrets = await HistorySecretsAsync().ConfigureAwait(false);
        var prompt = await UiThread.Run(() =>
        {
            RequireIdle();
            var snapshot = RequireWorkbenchTarget(request.GhDocumentId);
            var serial = _host!.DocumentSerial.ToString(CultureInfo.InvariantCulture);
            var state = GhWorkbenchProjection.Create(snapshot.Graph, serial, declaredStages: snapshot.Stages,
                bakeTargets: snapshot.BakeTargets, secrets: secrets, locale: _settings.Locale);
            return new SendPromptRequest(GhWorkbenchProjection.RepairPrompt(state, request.NodeGuid, _settings.Locale),
                ArchitecturalMode: false, IncludeSelection: false, DocumentId: serial, ParametricMode: true);
        }).ConfigureAwait(false);
        await StartRunAsync(prompt).ConfigureAwait(false);
    }

    private async Task TidyWorkbenchAsync(GhTidyCanvasRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        var started = false; var applied = false;
        try
        {
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            var setup = await UiThread.Run(() =>
            {
                RequireIdle();
                if (!_tidySnapshotIssued) throw GhI18n.Error("gh.documentChanged", _settings.Locale);
                var snapshot = RequireWorkbenchTarget(request.GhDocumentId, requireCommitted: request.ApplyLayout);
                var serial = _host!.DocumentSerial;
                _host.MonitorPreview(PreviewInvalidated);
                _runCancellation = new CancellationTokenSource(); _runId = Guid.NewGuid(); _busy = true; started = true;
                Emit(new RunStateChangedEvent(true));
                return (serial, snapshot.Revision, Gate: _safety!, Token: _runCancellation.Token);
            }).ConfigureAwait(false);
            void Validate()
            {
                if (_disposed || _invalidated || !_tidySnapshotIssued || RequireHost().DocumentSerial != setup.serial ||
                    RequireWorkbenchTarget(request.GhDocumentId, requireCommitted: request.ApplyLayout).Revision != setup.Revision)
                    throw GhI18n.Error("gh.documentChanged", _settings.Locale);
            }
            var args = JsonSerializer.SerializeToElement(new { ghDocumentId = request.GhDocumentId,
                applyLayout = request.ApplyLayout, renameGenericSliders = request.RenameGenericSliders, expectedRevision = setup.Revision });
            await ParameterApplyOperation.RunAsync(request.ApplyLayout, setup.Gate, GhI18n.Text("gh.tidy.title", _settings.Locale),
                args.GetRawText(), token => UiThread.Run(() => { token.ThrowIfCancellationRequested(); Validate(); }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested(); Validate();
                    var result = new GrasshopperToolsAdapter(_host!, _settings.Locale).TidyCanvas(args, token);
                    using var json = JsonDocument.Parse(result.ContentText);
                    var data = json.RootElement; applied = data.GetProperty("applied").GetBoolean();
                    if (applied)
                    {
                        _undo.Invalidate(); _parameters?.Clear(); _session?.Clear(); _preview?.Clear();
                        try { RefreshWorkbench(secrets, expectedRuntimeId: request.GhDocumentId); }
                        catch (Exception) { Message(PluginI18n.Text("panel.parametersUnavailable", _settings.Locale), true); }
                    }
                    var summary = GhGraphExplainer.Cap(GhSecretScrubber.Scrub(data.GetProperty("markdownSummary").GetString()!, secrets));
                    Emit(new GhCanvasExplainedEvent(request.GhDocumentId, applied, summary, data.GetProperty("movedCount").GetInt32(),
                        data.GetProperty("renamedCount").GetInt32(), data.GetProperty("groupCount").GetInt32()));
                    if (data.GetProperty("finalizationDiagnostic").ValueKind == JsonValueKind.String)
                        Message(GhI18n.Text("gh.finalizationFailed", _settings.Locale), true);
                    return result;
                }), setup.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            var hasRedo = error.Data["i18nKey"] as string == "gh.tidy.redoHistory";
            await UiThread.Run(() =>
            {
                if (!_disposed) Emit(new GhTidyRejectedEvent(request.GhDocumentId,
                    hasRedo ? GhI18n.Text("gh.tidy.redoHistory", _settings.Locale) : null));
            }).ConfigureAwait(false);
            if (!hasRedo) throw;
        }
        finally
        {
            try
            {
                if (started) await UiThread.Run(() =>
                {
                    _runCancellation?.Dispose(); _runCancellation = null; _busy = false;
                    Emit(new RunStateChangedEvent(false, applied ? "completed" : null, CanUndoLastTurn()));
                }).ConfigureAwait(false);
            }
            finally { _configurationLock.Release(); }
        }
    }

    private async Task BakeWorkbenchAsync(GhBakeOutputsRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        uint serial = 0; var started = false; var committed = false; var undoStarted = false;
        try
        {
            var setup = await UiThread.Run(() =>
            {
                RequireIdle();
                var snapshot = RequireWorkbenchTarget(request.GhDocumentId, requireCommitted: true);
                var selected = request.NodeGuids ?? snapshot.BakeTargets;
                if (selected.Count == 0 || selected.Any(id => !snapshot.BakeTargets.Contains(id, StringComparer.Ordinal)))
                    throw GhI18n.Error("gh.bakeEmpty", _settings.Locale);
                serial = _host!.DocumentSerial;
                _host.MonitorPreview(PreviewInvalidated);
                _runCancellation = new CancellationTokenSource(); _runId = Guid.NewGuid(); _busy = true; started = true;
                Emit(new RunStateChangedEvent(true));
                return (snapshot.Revision, Gate: _safety!, Token: _runCancellation.Token, Selected: selected.ToArray());
            }).ConfigureAwait(false);
            var approval = await ParameterApplyOperation.RunAsync(true, setup.Gate, GhI18n.Text("gh.workbench.bakeTitle", _settings.Locale),
                JsonSerializer.Serialize(new { documentSerial = serial, request.GhDocumentId, request.TargetLayer, nodeGuids = setup.Selected }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (RequireWorkbenchTarget(request.GhDocumentId).Revision != setup.Revision) throw GhI18n.Error("gh.documentChanged", _settings.Locale);
                }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (RequireWorkbenchTarget(request.GhDocumentId).Revision != setup.Revision) throw GhI18n.Error("gh.documentChanged", _settings.Locale);
                    _undo.Begin(serial); undoStarted = true; _diff.Clear(); _preview!.ResetDiff();
                    Emit(new DiffUpdatedEvent([], [], []));
                    var args = new Dictionary<string, object> { ["ghDocumentId"] = request.GhDocumentId, ["nodeTargets"] = setup.Selected };
                    if (request.TargetLayer is not null) args["targetLayer"] = request.TargetLayer;
                    return new GrasshopperToolsAdapter(_host!, _settings.Locale).Invoke("gh_bake_outputs", JsonSerializer.SerializeToElement(args), token);
                }), setup.Token).ConfigureAwait(false);
            if (!approval.Approved) return;
            var result = approval.Result!;
            committed = result.Success;
            if (!committed) throw GhI18n.Error("gh.readbackFailed", _settings.Locale);
            await UiThread.Run(() =>
            {
                _session?.Clear(); ClearSpatialInteractions(); _preview?.Clear(); _diff.Apply(result);
                BridgeDiffItem[] Items(PreviewKind kind) => _diff.Items.Where(item => item.Kind == kind)
                    .Select(item => new BridgeDiffItem(item.ObjectId.ToString(), item.ObjectId.ToString())).ToArray();
                Emit(new DiffUpdatedEvent(Items(PreviewKind.Add), Items(PreviewKind.Modify), Items(PreviewKind.Delete)));
                Message(GhI18n.Text("gh.workbench.baked", _settings.Locale));
            }).ConfigureAwait(false);
            try { await PublishWorkbenchAsync(serial).ConfigureAwait(false); }
            catch (Exception) { await UiThread.Run(() => Message(PluginI18n.Text("panel.parametersUnavailable", _settings.Locale), true)).ConfigureAwait(false); }
        }
        finally
        {
            try
            {
                if (started) await UiThread.Run(() =>
                {
                    foreach (var pending in _approvals.Values) pending.TrySetCanceled();
                    _approvals.Clear(); _runCancellation?.Dispose(); _runCancellation = null; _busy = false;
                    if (undoStarted) _undo.Complete(committed && !_invalidated, RhinoDoc.ActiveDoc?.NextUndoRecordSerialNumber ?? 0);
                    Emit(new RunStateChangedEvent(false, committed ? "completed" : "declined", CanUndoLastTurn()));
                }).ConfigureAwait(false);
            }
            finally { _configurationLock.Release(); }
        }
    }

    private async Task SaveWorkbenchSkillAsync(GhSaveAsSkillRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        GhSkillExportResult? receipt = null;
        try
        {
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            var prepared = await UiThread.Run(() =>
            {
                RequireIdle();
                var snapshot = RequireWorkbenchTarget(request.GhDocumentId, requireCommitted: true);
                var document = _host!.BoundDocument();
                var root = string.IsNullOrWhiteSpace(document.Path) ? null : Path.GetDirectoryName(document.Path);
                if (root is null) throw GhI18n.Error("gh.export.path", _settings.Locale);
                var controls = _parameters?.ObserveWorkbench(snapshot)?.Controls ?? [];
                var archive = new GrasshopperToolsAdapter(_host, _settings.Locale).ExportWorkbenchArchive(request.GhDocumentId, snapshot.Revision);
                return (Serial: document.RuntimeSerialNumber, Request: new GhSkillExportRequest(root, request.Slug, request.Name, request.NameZh, request.Description, archive, controls));
            }).ConfigureAwait(false);
            var saved = await Task.Run(() => new GhSkillExporter(_settings.Locale).Export(prepared.Request, secrets)).ConfigureAwait(false);
            receipt = saved;
            await UiThread.Run(() =>
            {
                if (_disposed) return;
                if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber == prepared.Serial)
                {
                    _undo.Invalidate(); ResetModelingContext(); ReloadSkills(RhinoDoc.ActiveDoc);
                }
                Emit(new GhSkillSavedEvent(true, saved.Slug, GhSecretScrubber.Scrub(saved.SkillPath, secrets), GhI18n.Text("gh.export.saved", _settings.Locale)));
            }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
            await UiThread.Run(() =>
            {
                if (_disposed || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != prepared.Serial) return;
                RequireHost().MonitorPreview(PreviewInvalidated);
                RefreshWorkbench(secrets);
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await UiThread.Run(() =>
            {
                var key = error.Data["i18nKey"] as string;
                Emit(new GhSkillSavedEvent(receipt is not null, GhWorkbenchContractRules.ValidSlug(request.Slug) ? request.Slug : null, null,
                    GhI18n.Text(receipt is not null ? "gh.export.refreshFailed" : key?.StartsWith("gh.", StringComparison.Ordinal) == true ? key : "gh.export.write", _settings.Locale)));
            }).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task PublishWorkbenchPreviewAsync(ApplyParametersRequest request, ToolCallResult result, uint serial)
    {
        var secrets = await HistorySecretsAsync().ConfigureAwait(false);
        await UiThread.Run(() =>
        {
            if (_disposed || _invalidated || _host?.DocumentSerial != serial || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != serial ||
                _workbench is not { Available: true, ControlsCard: { } card } state || card.CardId != request.CardId) return;
            using var content = JsonDocument.Parse(result.ContentText);
            if (!content.RootElement.TryGetProperty("graph", out var graphJson)) return;
            var graph = graphJson.Deserialize<GhGraphSnapshot>(WorkbenchJson);
            if (graph?.RuntimeId != request.TargetId) return;
            double? Metric(string name) => content.RootElement.TryGetProperty(name, out var metric) && metric.ValueKind == JsonValueKind.Number && metric.TryGetDouble(out var value) ? value : null;
            var candidate = card with { Controls = card.Controls.Select(control => control with { Value = request.Values[control.Name] }).ToArray() };
            SetWorkbench(GhWorkbenchProjection.Create(graph, serial.ToString(CultureInfo.InvariantCulture), candidate,
                state.Stages.Select(stage => new GhRecipeStage(stage.Id, stage.Title, stage.ColorHex)).ToArray(), state.BakeTargetGuids,
                Metric("gfaM2"), Metric("wwrPct"), secrets, _settings.Locale) with { PreviewOnly = true });
        }).ConfigureAwait(false);
    }
}
