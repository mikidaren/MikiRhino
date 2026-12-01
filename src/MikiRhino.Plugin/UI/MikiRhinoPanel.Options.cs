using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Options.Localization;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private OptionsToolsAdapter? _options;
    private readonly ConcurrentDictionary<Task, byte> _optionTasks = new();
    private long _optionGeneration;

    private Task HandleDesignOptionAsync(string setId, string? optionId, bool commit)
    {
        var task = HandleDesignOptionCoreAsync(setId, optionId, commit, Interlocked.Read(ref _optionGeneration));
        _optionTasks.TryAdd(task, 0);
        _ = task.ContinueWith(completed => _optionTasks.TryRemove(completed, out _), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private async Task HandleDesignOptionCoreAsync(string setId, string? optionId, bool commit, long generation)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        var started = false; var completed = false; var undoStarted = false; uint serial = 0;
        try
        {
            var setup = await UiThread.Run(() =>
            {
                RequireIdle(); RequireOptionGeneration(generation);
                if (_disposed || _invalidated || _options is null || _safety is null || _host is null)
                    throw OptionsI18n.Error("options.stale", _settings.Locale);
                var card = _options.Require(setId, optionId, commit);
                serial = _host.DocumentSerial;
                _runCancellation = new CancellationTokenSource(); _runId = Guid.NewGuid(); _busy = true; started = true;
                Emit(new RunStateChangedEvent(true));
                return (Adapter: _options, Gate: _safety, Token: _runCancellation.Token, Card: card);
            }).ConfigureAwait(false);
            var result = await ParameterApplyOperation.RunAsync(commit, setup.Gate,
                OptionsI18n.Text("options.commitTitle", _settings.Locale), setup.Card.Title + "\n" +
                    JsonSerializer.Serialize(new { documentSerial = serial, setId, optionId,
                        option = setup.Card.Options.SingleOrDefault(x => x.OptionId == optionId)?.Code }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested(); RequireOptionGeneration(generation);
                    setup.Adapter.Require(setId, optionId, commit);
                }),
                token => UiThread.Run(() =>
                {
                    token.ThrowIfCancellationRequested(); RequireOptionGeneration(generation);
                    setup.Adapter.Require(setId, optionId, commit);
                    if (commit)
                    {
                        _undo.Begin(serial); undoStarted = true; _diff.Clear();
                        Emit(new DiffUpdatedEvent([], [], []));
                    }
                    var name = optionId is null ? "options_discard" : commit ? "options_commit" : "options_preview";
                    var arguments = optionId is null ? JsonSerializer.SerializeToElement(new { setId })
                        : JsonSerializer.SerializeToElement(new { setId, optionId });
                    return setup.Adapter.Invoke(name, arguments, token);
                }), setup.Token).ConfigureAwait(false);
            if (!result.Approved) return;
            var receipt = result.Result!; completed = receipt.Success;
            if (!completed) throw OptionsI18n.Error("options.failed", _settings.Locale);
            using (var content = JsonDocument.Parse(receipt.ContentText))
                if (content.RootElement.TryGetProperty("nativeResult", out var native) && native.ValueKind == JsonValueKind.Object &&
                    native.TryGetProperty("finalizationDiagnostic", out _))
                    await UiThread.Run(() => Message(OptionsI18n.Text("options.finalization", _settings.Locale), true)).ConfigureAwait(false);
            if (commit) await UiThread.Run(() =>
            {
                _session?.Clear(); _parameters?.Clear(); _markupCapture = null;
                _diff.Apply(receipt);
                BridgeDiffItem[] Items(PreviewKind kind) => _diff.Items.Where(x => x.Kind == kind)
                    .Select(x => new BridgeDiffItem(x.ObjectId.ToString(), x.ObjectId.ToString())).ToArray();
                Emit(new DiffUpdatedEvent(Items(PreviewKind.Add), Items(PreviewKind.Modify), Items(PreviewKind.Delete)));
                Emit(new SpatialInteractionsClearedEvent(serial.ToString(CultureInfo.InvariantCulture)));
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (error.Data["i18nKey"] is string key && key.StartsWith("options.", StringComparison.Ordinal))
        {
            await UiThread.Run(() => Message(OptionsI18n.Text(key, _settings.Locale), true)).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (started) await UiThread.Run(() =>
                {
                    foreach (var approval in _approvals.Values) approval.TrySetCanceled();
                    _approvals.Clear();
                    if (_runCancellation?.IsCancellationRequested == true && !_invalidated)
                    {
                        _options?.Invalidate();
                        if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber == serial) _preview?.Clear();
                    }
                    _runCancellation?.Dispose(); _runCancellation = null; _busy = false;
                    if (undoStarted) _undo.Complete(completed && !_invalidated, RhinoDoc.ActiveDoc?.NextUndoRecordSerialNumber ?? 0);
                    Emit(new RunStateChangedEvent(false, completed ? "completed" : "declined", CanUndoLastTurn()));
                }).ConfigureAwait(false);
            }
            finally { _configurationLock.Release(); }
        }
    }

    private void RequireOptionGeneration(long generation)
    {
        if (generation != Interlocked.Read(ref _optionGeneration)) throw OptionsI18n.Error("options.stale", _settings.Locale);
    }
}
