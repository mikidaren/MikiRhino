using System.Globalization;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private sealed record CapturedMarkup(string Id, uint Serial, string Camera, string Revision);
    private CapturedMarkup? _markupCapture;
    private ParameterInteractionController? _parameters;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Task, byte> _parameterTasks = new();
    private readonly ParameterRequestQueue _parameterRequests = new();

    private Task CaptureMarkupAsync(CaptureForMarkupRequest request) => UiThread.Run(() =>
    {
        RequireIdle();
        if (_disposed || request.DocumentId is null) throw PluginI18n.Error("panel.markupStale", _settings.Locale);
        var host = RequireSelectionHost(request.DocumentId);
        var doc = host.BoundDocument();
        var viewport = doc.Views.ActiveView?.ActiveViewport ?? throw HostMessages.Error("host.viewportUnavailable", _settings.Locale);
        var camera = JsonSerializer.Serialize(new
        {
            documentSerial = doc.RuntimeSerialNumber, viewport = viewport.Name, units = doc.ModelUnitSystem.ToString(),
            eye = new[] { viewport.CameraLocation.X, viewport.CameraLocation.Y, viewport.CameraLocation.Z },
            target = new[] { viewport.CameraTarget.X, viewport.CameraTarget.Y, viewport.CameraTarget.Z },
            parallel = viewport.IsParallelProjection
        });
        var image = ViewportMarkupAttachment.PngPrefix + host.CaptureViewportBase64(request.Width ?? 1280, request.Height ?? 720);
        new ViewportMarkupAttachment(image, camera).Validate();
        var capture = new CapturedMarkup(Guid.NewGuid().ToString("N"), doc.RuntimeSerialNumber, camera,
            ParameterInteractionController.DocumentRevision(doc));
        _markupCapture = capture;
        Emit(new MarkupCapturedEvent(SelectionSummary.CleanLabel(viewport.Name, 256), camera, image,
            capture.Id, doc.RuntimeSerialNumber.ToString(CultureInfo.InvariantCulture)));
    });

    private ViewportMarkupAttachment? ConsumeMarkup(SendPromptRequest request, RhinoDoc doc)
    {
        if (request.AnnotatedViewportImage is null)
        {
            if (request.MarkupCaptureId is not null || request.CameraSummary is not null || request.MarkupNote is not null)
                throw PluginI18n.Error("panel.markupStale", _settings.Locale);
            return null;
        }
        if (_markupCapture is not { } capture || request.MarkupCaptureId != capture.Id || capture.Serial != doc.RuntimeSerialNumber ||
            request.CameraSummary != capture.Camera || capture.Revision != ParameterInteractionController.DocumentRevision(doc))
            throw PluginI18n.Error("panel.markupStale", _settings.Locale);
        var attachment = new ViewportMarkupAttachment(request.AnnotatedViewportImage, capture.Camera, request.MarkupNote);
        attachment.Validate();
        _markupCapture = null;
        return attachment;
    }

    private Task ObserveParametersAsync(string name, JsonElement args, ToolCallResult result, uint serial) => UiThread.Run(() =>
    {
        if (_disposed || _invalidated || _host?.DocumentSerial != serial || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != serial) return;
        try
        {
            var card = _parameters?.Observe(name, args, result);
            if (card is not null) Emit(card);
        }
        catch (Exception)
        {
            // A completed CAD batch remains completed if optional control projection is unavailable.
            Message(PluginI18n.Text("panel.parametersUnavailable", _settings.Locale), true);
        }
    });

    private Task ApplyParametersAsync(ApplyParametersRequest request)
    {
        var task = ApplyParametersCoreAsync(request, _parameterRequests.Enqueue(request.Commit));
        _parameterTasks.TryAdd(task, 0);
        _ = task.ContinueWith(completed => _parameterTasks.TryRemove(completed, out _),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private async Task ApplyParametersCoreAsync(ApplyParametersRequest request, ParameterRequestQueue.Ticket ticket)
    {
        using var permit = await _parameterRequests.EnterAsync(_configurationLock, ticket).ConfigureAwait(false);
        if (permit is null) return;
        uint serial = 0;
        var started = false; var completed = false; var undoStarted = false;
        try
        {
            var setup = await UiThread.Run(() =>
            {
                _parameterRequests.RequireValid(ticket);
                RequireIdle();
                if (_disposed || _invalidated || _parameters is null || _host is null || _safety is null)
                    throw PluginI18n.Error("panel.parametersStale", _settings.Locale);
                var card = _parameters.Require(request);
                serial = _host.DocumentSerial;
                _runCancellation = new CancellationTokenSource();
                _runId = Guid.NewGuid(); _busy = true; started = true;
                Emit(new RunStateChangedEvent(true));
                return (Controller: _parameters, Gate: _safety, Token: _runCancellation.Token, Card: card);
            }).ConfigureAwait(false);
            var operation = await ParameterApplyOperation.RunAsync(request.Commit, setup.Gate,
                PluginI18n.Text("panel.parametersApply", _settings.Locale), setup.Card.Title + "\n" +
                    JsonSerializer.Serialize(new { documentSerial = serial, request.TargetKind, request.TargetId, request.Values }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    _parameterRequests.RequireValid(ticket);
                    setup.Controller.Require(request);
                }),
                async token =>
                {
                    await UiThread.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        _parameterRequests.RequireValid(ticket);
                        if (request.Commit)
                        {
                            _undo.Begin(serial); undoStarted = true; _diff.Clear(); _preview!.ResetDiff();
                            Emit(new DiffUpdatedEvent([], [], []));
                        }
                    }).ConfigureAwait(false);
                    return await setup.Controller.ApplyAsync(request, token).ConfigureAwait(false);
                }, setup.Token).ConfigureAwait(false);
            if (!operation.Approved) return;
            var applied = operation.Result;
            completed = applied.Result.Success;
            if (!completed) throw PluginI18n.Error("panel.parametersFailed", _settings.Locale);
            await UiThread.Run(() =>
            {
                if (_disposed || _invalidated || RhinoDoc.ActiveDoc?.RuntimeSerialNumber != serial) return;
                if (request.Commit)
                {
                    _parameterRequests.CancelPending();
                    _session?.Clear(); _markupCapture = null;
                    _diff.Apply(applied.Result);
                    BridgeDiffItem[] Items(PreviewKind kind) => _diff.Items.Where(item => item.Kind == kind)
                        .Select(item => new BridgeDiffItem(item.ObjectId.ToString(), item.ObjectId.ToString())).ToArray();
                    Emit(new DiffUpdatedEvent(Items(PreviewKind.Add), Items(PreviewKind.Modify), Items(PreviewKind.Delete)));
                    Emit(new SpatialInteractionsClearedEvent(serial.ToString(CultureInfo.InvariantCulture)));
                    if (applied.Card is not null) Emit(applied.Card);
                    else Message(PluginI18n.Text("panel.parametersUnavailable", _settings.Locale), true);
                    Message(PluginI18n.Text("panel.parametersApplied", _settings.Locale));
                }
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (!request.Commit && error.Data["i18nKey"] as string == "gh.unsupportedApi")
        {
            throw PluginI18n.Error("panel.parameterPreviewUnsupported", _settings.Locale);
        }
        finally
        {
            if (started) await UiThread.Run(() =>
            {
                foreach (var approval in _approvals.Values) approval.TrySetCanceled();
                _approvals.Clear(); _runCancellation?.Dispose(); _runCancellation = null; _busy = false;
                if (undoStarted) _undo.Complete(completed && !_invalidated, RhinoDoc.ActiveDoc?.NextUndoRecordSerialNumber ?? 0);
                if (!completed && _host?.DocumentSerial == RhinoDoc.ActiveDoc?.RuntimeSerialNumber && !_invalidated) _preview?.Clear();
                Emit(new RunStateChangedEvent(false, completed ? "completed" : "declined", CanUndoLastTurn()));
            }).ConfigureAwait(false);
        }
    }

    private void ClearSpatialInteractions()
    {
        Interlocked.Increment(ref _optionGeneration);
        _markupCapture = null; _parameters?.Clear(); _options?.Invalidate();
        _parameterRequests.CancelPending();
        Emit(new SpatialInteractionsClearedEvent((RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0).ToString(CultureInfo.InvariantCulture)));
    }
}
