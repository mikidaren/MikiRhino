using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using Eto.Drawing;
using Eto.Forms;
using MikiRhino.Agent.Metering;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using MikiRhino.Providers;
using MikiRhino.Providers.Contracts;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using Rhino;
using Rhino.UI;

namespace MikiRhino.Plugin.UI;

[Guid("2776d34c-963d-4e55-8af1-445f5657658f")]
public sealed class MikiRhinoPanel : Panel
{
    private readonly WebView _view = new() { BrowserContextMenuEnabled = false };
    private readonly ISecretStore _secrets;
    private readonly SettingsStore _settingsStore;
    private readonly ModelProviderRouter _router;
    private readonly NativeWebViewChannel _channel;
    private readonly Task _initialization;
    private readonly SemaphoreSlim _configurationLock = new(1, 1);
    private readonly Dictionary<string, TaskCompletionSource<bool>> _approvals = new(StringComparer.Ordinal);
    private readonly ObjectDiffState _diff = new();
    private WorkspaceSettings _settings = new();
    private IReadOnlyList<BridgeModelDescriptor> _models = [];
    private SkillCatalog _skills = new([]);
    private RhinoCadHost? _host;
    private RhinoPreviewConduit? _preview;
    private ModelingSession? _session;
    private SafetyGate? _safety;
    private CancellationTokenSource? _runCancellation;
    private Dialog? _runDialog;
    private Task? _runTask;
    private bool _closingDialog;
    private bool _busy;
    private bool _invalidated;
    private bool _disposed;
    private bool _transportFailed;
    private long _sequence;

    public MikiRhinoPanel()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino");
        _secrets = new WindowsDpapiSecretStore(Path.Combine(directory, "secrets"));
        _settingsStore = new SettingsStore(Path.Combine(directory, "settings.json"));
        _router = new ModelProviderRouter(_secrets);
        Content = _view;
        _channel = new NativeWebViewChannel(_view, Receive, TransportUnavailable);
        _view.OpenNewWindow += (_, args) => args.Cancel = true;
        _view.DocumentLoading += (_, args) => args.Cancel = args.Uri.AbsoluteUri != "about:blank";
        _initialization = InitializeAsync();
        RhinoDoc.ActiveDocumentChanged += ActiveDocumentChanged;
        _view.LoadHtml(EmbeddedHtml());
    }

    private async Task InitializeAsync()
    {
        var settings = await _settingsStore.LoadAsync().ConfigureAwait(false);
        // Profile names supplied by files are never allowed to bind one endpoint's key to another.
        var endpoint = BoundEndpoint(settings.Endpoint.Kind, settings.Endpoint.BaseUrl, settings.Endpoint.ModelId);
        await UiThread.Run(() => _settings = settings with { Endpoint = endpoint }).ConfigureAwait(false);
    }

    private async void Receive(string json)
    {
        try
        {
            var (_, request) = UiBridgeCodec.ParseRequest(json);
            json = string.Empty;
            await _initialization.ConfigureAwait(false);
            if (_disposed) return;
            switch (request)
            {
                case ReadyRequest: await HydrateAsync().ConfigureAwait(false); break;
                case StopRunRequest: await UiThread.Run(CancelRun).ConfigureAwait(false); break;
                case ResolveApprovalRequest approval: await ResolveApprovalAsync(approval).ConfigureAwait(false); break;
                case SendPromptRequest prompt: await StartRunAsync(prompt).ConfigureAwait(false); break;
                case NewChatRequest: await NewChatAsync().ConfigureAwait(false); break;
                case SetExecutionModeRequest mode: await SetModeAsync(mode.Yolo).ConfigureAwait(false); break;
                case SaveSettingsRequest settings: await SaveSettingsAsync(settings).ConfigureAwait(false); break;
                case RefreshModelsRequest: await RefreshModelsAsync().ConfigureAwait(false); break;
                case FocusObjectRequest focus:
                    await UiThread.Run(() => { RequireHost().ZoomToObjects([Guid.Parse(focus.ObjectId)]); _preview!.Highlight(Guid.Parse(focus.ObjectId)); }).ConfigureAwait(false);
                    break;
                case PreviewDiffRequest preview:
                    await UiThread.Run(() => { if (_preview is not null) { if (preview.Enabled) _preview.SetPreview(PreviewItems()); else _preview.Clear(); } }).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            var key = error.Data["i18nKey"] as string;
            await ShowErrorAsync(key?.StartsWith("panel.", StringComparison.Ordinal) == true ? key : "panel.requestFailed").ConfigureAwait(false);
        }
    }

    private static ProviderEndpointConfig BoundEndpoint(ProviderKind kind, string url, string model)
    {
        var normalized = new ProviderEndpointConfig(kind, url, model, allowMissingKeyForLoopback: true);
        return new ProviderEndpointConfig(kind, normalized.BaseUrl, model,
            "endpoint-" + ModelProviderRouter.GetEndpointFingerprint(normalized), allowMissingKeyForLoopback: true);
    }

    private async Task SaveSettingsAsync(SaveSettingsRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await UiThread.Run(RequireIdle).ConfigureAwait(false);
            if (!Enum.TryParse<ProviderKind>(request.ProviderKind, false, out var kind) || !Enum.IsDefined(kind))
                throw PluginI18n.Error("panel.requestFailed");
            var next = BoundEndpoint(kind, request.BaseUrl, request.ModelId);
            string? key = request.ApiKey;
            request = request with { ApiKey = null };
            try { if (!string.IsNullOrEmpty(key)) await _secrets.SetSecretAsync(next.ProfileId, key).ConfigureAwait(false); }
            finally { key = null; }
            var settings = await UiThread.Run(() => _settings with { Endpoint = next, Locale = request.Locale }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { _settings = settings; _models = []; }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task SetModeAsync(bool yolo)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = await UiThread.Run(() => { RequireIdle(); return _settings with { Yolo = yolo }; }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { _settings = settings; if (_safety is not null) _safety.Mode = yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval; }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task RefreshModelsAsync()
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var endpoint = await UiThread.Run(() => { RequireIdle(); return _settings.Endpoint; }).ConfigureAwait(false);
            // Only this endpoint's credential profile is read; no history is sent by discovery.
            var models = await _router.ListModelsAsync(endpoint).ConfigureAwait(false);
            await UiThread.Run(() => _models = models.Select(model => new BridgeModelDescriptor(model.Id, model.DisplayName, model.ProviderKind.ToString())).ToArray()).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task HydrateAsync()
    {
        var settings = await UiThread.Run(() => _settings).ConfigureAwait(false);
        var key = await _secrets.GetSecretAsync(settings.Endpoint.ProfileId).ConfigureAwait(false);
        var hasKey = !string.IsNullOrEmpty(key);
        key = null;
        await UiThread.Run(() =>
        {
            var document = RhinoDoc.ActiveDoc;
            ReloadSkills(document);
            var skills = _skills.ToSlashCommands().Select(skill => new BridgeSkillMetadata(skill.Id, skill.SlashCommand,
                skill.NameEn, skill.NameZh, skill.DescriptionEn, skill.DescriptionZh)).Append(new BridgeSkillMetadata(
                "grasshopper-guidance", "/grasshopper", PluginI18n.Text("panel.grasshopperName"), PluginI18n.Text("panel.grasshopperName", "zh-CN"),
                PluginI18n.Text("panel.grasshopperDescription"), PluginI18n.Text("panel.grasshopperDescription", "zh-CN"))).ToArray();
            Emit(new HydratedEvent(settings.Locale, new SettingsSummary(hasKey, settings.Endpoint.Kind.ToString(),
                settings.Endpoint.BaseUrl, settings.Endpoint.ModelId), _models, skills, settings.Yolo,
                document?.Name ?? PluginI18n.Text("panel.documentUnavailable", settings.Locale),
                document?.ModelUnitSystem.ToString() ?? PluginI18n.Text("panel.unitsUnavailable", settings.Locale)));
        }).ConfigureAwait(false);
    }

    private void ReloadSkills(RhinoDoc? document)
    {
        var builtIn = Path.Combine(Path.GetDirectoryName(typeof(MikiRhinoPanel).Assembly.Location)!, "skills", "builtin");
        var global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "miki-rhino", "skills");
        var project = string.IsNullOrWhiteSpace(document?.Path) ? null : Path.Combine(Path.GetDirectoryName(document.Path)!, ".miki-rhino", "skills");
        var loaded = new SkillLoader().Load(builtIn, global, project);
        _skills = new SkillCatalog(loaded.Skills);
        foreach (var issue in loaded.Errors) Message(issue.GetMessage(_settings.Locale), isError: true);
    }

    private RhinoCadHost RequireHost()
    {
        var document = RhinoDoc.ActiveDoc ?? throw PluginI18n.Error("panel.noDocument", _settings.Locale);
        if (_host is not null && _host.DocumentSerial != document.RuntimeSerialNumber)
            throw PluginI18n.Error("panel.newChatRequired", _settings.Locale);
        if (_host is null)
        {
            ReloadSkills(document);
            _host = new RhinoCadHost(document.RuntimeSerialNumber, _settings.Locale);
            _preview = new RhinoPreviewConduit(document.RuntimeSerialNumber, _settings.Locale);
            _safety = new SafetyGate(_settings.Yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval, RequestApprovalAsync);
            var tools = new SkillToolRegistry(new InProcessCadTools(_host, _preview, _settings.Locale), _skills, _settings.Locale);
            _session = new ModelingSession(_router.GetProvider, _secrets, tools, _safety);
        }
        return _host;
    }

    private async Task StartRunAsync(SendPromptRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        Dialog dialog;
        RhinoDoc document;
        try
        {
            (dialog, document) = await UiThread.Run(() =>
            {
                RequireIdle();
                if (_invalidated) throw PluginI18n.Error("panel.newChatRequired", _settings.Locale);
                RequireHost();
                var active = RhinoDoc.ActiveDoc!;
                _diff.Clear();
                _preview!.ResetDiff();
                Emit(new DiffUpdatedEvent([], [], []));
                var window = new Dialog { Title = PluginI18n.Text("panel.runTitle", _settings.Locale), ClientSize = new Size(700, 760), Resizable = true };
                window.Closing += (_, args) => { if (!_closingDialog) { args.Cancel = true; CancelRun(); } };
                window.Shown += (_, _) => _runTask = Task.Run(() => RunTurnAsync(request));
                try
                {
                    _runTask = null;
                    _closingDialog = false;
                    _runCancellation = new CancellationTokenSource();
                    _busy = true;
                    Content = null;
                    window.Content = _view;
                    _runDialog = window;
                    Emit(new RunStateChangedEvent(true));
                    return (window, active);
                }
                catch
                {
                    _closingDialog = true;
                    window.Content = null;
                    Content = _transportFailed ? TransportDiagnostic() : _view;
                    window.Dispose();
                    _runDialog = null;
                    _runCancellation?.Dispose();
                    _runCancellation = null;
                    _busy = false;
                    Emit(new RunStateChangedEvent(false, "failed"));
                    throw;
                }
            }).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
        try
        {
            var modal = await UiThread.Run(() => dialog.ShowModalAsync(RhinoEtoApp.MainWindowForDocument(document))).ConfigureAwait(false);
            await modal.ConfigureAwait(false);
        }
        finally
        {
            var activeTask = await UiThread.Run(() => { CancelRun(); return _runTask; }).ConfigureAwait(false);
            try { if (activeTask is not null) await activeTask.ConfigureAwait(false); }
            finally
            {
                await UiThread.Run(() =>
                {
                    _closingDialog = true;
                    dialog.Content = null;
                    if (!_disposed) Content = _transportFailed ? TransportDiagnostic() : _view;
                    _runCancellation?.Dispose();
                    _runCancellation = null;
                    _busy = false;
                    dialog.Dispose();
                    _runDialog = null;
                    if (activeTask is null || activeTask.IsFaulted) Emit(new RunStateChangedEvent(false, "failed"));
                }).ConfigureAwait(false);
            }
        }
    }

    private async Task RunTurnAsync(SendPromptRequest request)
    {
        ITransactionScope? turn = null;
        var pendingText = new ConcurrentQueue<HostToUiEvent>();
        var outcome = "failed";
        var cleanupSucceeded = false;
        try
        {
            var setup = await UiThread.Run(() =>
            {
                var host = RequireHost();
                var document = host.GetSnapshot();
                turn = host.BeginModelingTurn(PluginI18n.Text("panel.runTitle", _settings.Locale));
                return (Document: document, Settings: _settings, Session: _session!, Token: _runCancellation!.Token, Prompt: ExpandPrompt(request));
            }).ConfigureAwait(false);
            var events = new ModelingSessionEvents
            {
                TextDelta = (id, text) => pendingText.Enqueue(new StreamDeltaEvent(id, text)),
                MessageCommitted = (id, message) =>
                {
                    if (message.Role == ChatRole.Tool) return;
                    var text = message.Role == ChatRole.User ? request.Text : string.Concat(message.Content.OfType<TextPart>().Select(part => part.Text));
                    var translated = new MessageCommittedEvent(new BridgeChatMessage(id, message.Role.ToString().ToLowerInvariant(), text));
                    if (message.Role == ChatRole.Assistant) pendingText.Enqueue(translated); else QueueEvent(translated);
                },
                ToolStarted = (id, name) => QueueEvent(new ToolActivityEvent(id, name, "running", "")),
                ToolCompleted = (id, name, result) =>
                {
                    QueueEvent(new ToolActivityEvent(id, name, result.Success ? "done" : "error", PluginI18n.Text(result.Success ? "panel.toolDone" : "panel.toolError", setup.Settings.Locale)));
                    _ = UpdateDiffAsync(result);
                },
                MetricsUpdated = metrics => QueueEvent(Metrics(metrics))
            };
            var result = await setup.Session.RunAsync(setup.Prompt, setup.Settings.Endpoint, setup.Document,
                new ModelingRunOptions(ArchitecturalMode: request.ArchitecturalMode, EnablePromptCaching: true, Locale: setup.Settings.Locale), events, setup.Token).ConfigureAwait(false);
            outcome = result.Outcome;
            await UiThread.Run(() =>
            {
                if (outcome == "completed" && !setup.Token.IsCancellationRequested)
                {
                    turn!.Complete();
                    turn.Dispose();
                    turn = null;
                    cleanupSucceeded = true;
                    while (pendingText.TryDequeue(out var message)) Emit(message);
                    PublishPlan();
                }
                else
                {
                    outcome = setup.Token.IsCancellationRequested ? "cancelled" : outcome;
                    turn!.Dispose();
                    turn = null;
                    cleanupSucceeded = true;
                    _invalidated = true;
                    _diff.Clear();
                    _preview!.Clear();
                    Emit(new DiffUpdatedEvent([], [], []));
                    Message(PluginI18n.Text("panel.rolledBack", _settings.Locale), isError: true);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            outcome = "failed";
            await UiThread.Run(() => _invalidated = true).ConfigureAwait(false);
            await ShowErrorAsync("panel.requestFailed").ConfigureAwait(false);
        }
        finally
        {
            await UiThread.Run(() =>
            {
                try
                {
                    if (turn is not null) { turn.Dispose(); cleanupSucceeded = true; }
                }
                catch (Exception) { Message(PluginI18n.Text("panel.cleanupFailed", _settings.Locale), isError: true); }
                finally
                {
                    try
                    {
                        if (!cleanupSucceeded || outcome != "completed")
                        {
                            _invalidated = true;
                            _diff.Clear();
                            // Disposal releases retained copies even after a programmatic document switch.
                            _preview?.Dispose();
                            Emit(new DiffUpdatedEvent([], [], []));
                        }
                        foreach (var approval in _approvals.Values) approval.TrySetCanceled();
                        _approvals.Clear();
                        Emit(new RunStateChangedEvent(false, outcome));
                    }
                    finally
                    {
                        _runCancellation?.Dispose();
                        _runCancellation = null;
                        _closingDialog = true;
                        _runDialog?.Close();
                    }
                }
            }).ConfigureAwait(false);
        }
    }

    private string ExpandPrompt(SendPromptRequest request)
    {
        var skill = _skills.ResolveSlashInvocation(request.Text)?.Skill ?? _skills.GetBySlashCommand(request.SlashCommand);
        var guidance = request.SlashCommand == "/grasshopper" || request.Text.TrimStart().StartsWith("/grasshopper", StringComparison.Ordinal)
            ? PluginI18n.Text("panel.grasshopperGuidance", _settings.Locale) : skill?.BodyMarkdown;
        return guidance is null ? request.Text : PluginI18n.Text("panel.skillGuidance", _settings.Locale) + "\n" + guidance + "\n\n" +
            PluginI18n.Text("panel.userRequest", _settings.Locale) + "\n" + request.Text;
    }

    private async Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await UiThread.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _approvals.Add(request.ApprovalId, completion);
            Emit(new ApprovalRequestedEvent(request.ApprovalId, request.Kind.ToString(), request.Title, request.Description, request.NonBypassable));
        }).ConfigureAwait(false);
        using var cancellation = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        try { return await completion.Task.ConfigureAwait(false); }
        finally { await UiThread.Run(() => _approvals.Remove(request.ApprovalId)).ConfigureAwait(false); }
    }

    private Task ResolveApprovalAsync(ResolveApprovalRequest request) => UiThread.Run(() =>
    {
        if (!_approvals.TryGetValue(request.ApprovalId, out var completion)) return;
        if (request.Approved && request.Mode == "preview")
        {
            _preview?.SetPreview(PreviewItems());
            Message(PluginI18n.Text("panel.previewCurrent", _settings.Locale));
            return;
        }
        completion.TrySetResult(request.Approved);
    });

    private async Task UpdateDiffAsync(ToolCallResult result)
    {
        try
        {
            await UiThread.Run(() =>
            {
                if (_disposed || !_busy) return;
                _diff.Apply(result);
                BridgeDiffItem[] Items(PreviewKind kind) => _diff.Items.Where(item => item.Kind == kind)
                    .Select(item => new BridgeDiffItem(item.ObjectId.ToString(), item.ObjectId.ToString())).ToArray();
                Emit(new DiffUpdatedEvent(Items(PreviewKind.Add), Items(PreviewKind.Modify), Items(PreviewKind.Delete)));
            }).ConfigureAwait(false);
        }
        catch (Exception) { await ShowErrorAsync("panel.requestFailed").ConfigureAwait(false); }
    }

    private IReadOnlyList<PreviewItem> PreviewItems() => _diff.Items;

    private void PublishPlan()
    {
        var steps = _session!.Workflow.Steps.Select(step => new BridgePlanStep(step.Id, step.Title, step.Status.ToString().ToLowerInvariant())).ToArray();
        if (steps.Length > 0) Emit(new MessageCommittedEvent(new BridgeChatMessage(NextId(), "assistant", "", Plan: steps)));
    }

    private async Task NewChatAsync()
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await UiThread.Run(() =>
            {
                RequireIdle();
                _session?.Clear();
                _session = null;
                _host = null;
                _preview?.Dispose();
                _preview = null;
                _safety = null;
                _invalidated = false;
                _diff.Clear();
                Emit(new DiffUpdatedEvent([], [], []));
                Emit(new RunStateChangedEvent(false, "idle"));
            }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private void RequireIdle()
    {
        if (_busy) throw PluginI18n.Error("panel.busy", _settings.Locale);
    }
    private void CancelRun() => _runCancellation?.Cancel();
    private void ActiveDocumentChanged(object? sender, DocumentEventArgs args)
    {
        if (_busy) CancelRun();
        if (_host is not null && RhinoDoc.ActiveDoc?.RuntimeSerialNumber != _host.DocumentSerial) _invalidated = true;
        _ = HydrateAfterDocumentChangeAsync();
    }
    private async Task HydrateAfterDocumentChangeAsync()
    {
        try { await _initialization.ConfigureAwait(false); if (!_disposed) await HydrateAsync().ConfigureAwait(false); }
        catch (Exception) { await ShowErrorAsync("panel.requestFailed").ConfigureAwait(false); }
    }

    private void QueueEvent(HostToUiEvent message) => Application.Instance.AsyncInvoke(() =>
    {
        try { Emit(message); } catch (Exception) { TransportUnavailable(); }
    });
    private static MetricsUpdatedEvent Metrics(ModelingRunMetrics value) => new(value.InputTokens, value.OutputTokens,
        value.CachedInputTokens, (int)Math.Min(int.MaxValue, value.CallsWithUsage), (int)Math.Min(int.MaxValue, value.CallsWithoutUsage), value.WallTimeMs);
    private string NextId() => "host-" + Interlocked.Increment(ref _sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
    private void Emit(HostToUiEvent message)
    {
        if (!_disposed && _channel.IsReady) _channel.Send(UiBridgeCodec.SerializeEvent(NextId(), message));
    }
    private void Message(string text, bool isError = false) => Emit(new MessageCommittedEvent(new BridgeChatMessage(NextId(), "system", text, isError)));
    private Task ShowErrorAsync(string key) => UiThread.Run(() => { if (!_disposed) Message(PluginI18n.Text(key, _settings.Locale), true); });
    private void TransportUnavailable()
    {
        _transportFailed = true;
        CancelRun();
        if (!_disposed)
        {
            if (_runDialog is not null) _runDialog.Content = TransportDiagnostic();
            else Content = TransportDiagnostic();
        }
    }
    private Label TransportDiagnostic() => new() { Text = PluginI18n.Text("panel.transportUnavailable", _settings.Locale), Wrap = WrapMode.Word };

    private static string EmbeddedHtml()
    {
        using var resource = typeof(MikiRhinoPanel).Assembly.GetManifestResourceStream("MikiRhino.Plugin.Panel.html");
        var html = resource is null ? "<!doctype html><html><head></head><body>" + WebUtility.HtmlEncode(PluginI18n.Text("panel.missingBundle")) + "</body></html>"
            : new StreamReader(resource).ReadToEnd();
        const string policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; connect-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'\">";
        return html.Replace("<head>", "<head>" + policy, StringComparison.Ordinal);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            CancelRun();
            RhinoDoc.ActiveDocumentChanged -= ActiveDocumentChanged;
            _channel.Dispose();
            if (_runTask is null || _runTask.IsCompleted) { _preview?.Dispose(); _router.Dispose(); }
            else _ = _runTask.ContinueWith(_ => Application.Instance.AsyncInvoke(() => { _preview?.Dispose(); _router.Dispose(); }), TaskScheduler.Default);
        }
        base.Dispose(disposing);
    }
}
