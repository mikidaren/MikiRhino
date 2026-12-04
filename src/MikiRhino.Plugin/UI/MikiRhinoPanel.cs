using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Eto.Forms;
using MikiRhino.Agent.Metering;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Core.Sessions;
using Rhino.Commands;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using MikiRhino.Providers;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Auth;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using Rhino;

namespace MikiRhino.Plugin.UI;

[Guid("2776d34c-963d-4e55-8af1-445f5657658f")]
public sealed partial class MikiRhinoPanel : Panel, Rhino.UI.IPanel
{
    private readonly WebView? _view;
    private readonly WebViewInitializationGuard _webViewInitialization;
    private readonly PanelNavigationPolicy _navigation = new();
    private readonly PanelBootstrapState _bootstrap = new();
    private readonly UITimer _bootstrapTimeout = new() { Interval = 12 };
    private readonly ISecretStore _secrets;
    private readonly SettingsStore _settingsStore;
    private readonly SessionHistoryStore _historyStore;
    private readonly SemaphoreSlim _historyLock = new(1, 1);
    private readonly Dictionary<uint, List<SessionSummaryEntry>> _summaries = [];
    private readonly Dictionary<uint, string> _summaryPaths = [];
    private readonly Dictionary<uint, (SessionSaveTarget Target, SessionSummaryEntry[] Rows)> _pendingSummarySaves = [];
    private readonly HashSet<string> _summaryProfiles = new(StringComparer.Ordinal);
    private readonly LastTurnUndoGuard _undo = new();
    private uint? _lastHydratedDocument;
    private bool _performingUndo;
    private uint _observedUndo;

    private readonly ModelProviderRouter _router;
    private readonly NativeWebViewChannel _channel;
    private readonly Task _initialization;
    private readonly SemaphoreSlim _configurationLock = new(1, 1);
    private readonly ConcurrentDictionary<Task, byte> _nativeRequests = new();
    private readonly Dictionary<string, TaskCompletionSource<bool>> _approvals = new(StringComparer.Ordinal);
    private readonly ObjectDiffState _diff = new();
    private WorkspaceSettings _settings = new();
    private IReadOnlyList<BridgeModelDescriptor> _models = [];
    private SkillCatalog _skills = new([]);
    private RhinoCadHost? _host;
    private RhinoCadHost? _selectionHost;
    private RhinoPreviewConduit? _preview;
    private ModelingSession? _session;
    private SafetyGate? _safety;
    private CancellationTokenSource? _runCancellation;
    private Task? _runTask;
    private Guid _runId;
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
        _constraintStore = new DocumentConstraintStore(Path.Combine(directory, "sessions"));
        _historyStore = new SessionHistoryStore(Path.Combine(directory, "sessions"));
        _oauthTokens = new OAuthTokenStore(_secrets);
        _credentials = new ProviderAccessCoordinator(_secrets, _magpieConnection, _oauthTokens);
        _router = new ModelProviderRouter(_credentials);
        _webViewInitialization = new WebViewInitializationGuard(SynchronizationContext.Current ?? new EtoUiSynchronizationContext(),
            () => Application.Instance.AsyncInvoke(TransportUnavailable));
        try
        {
            var loader = Type.GetType("Eto.Wpf.Forms.Controls.WebView2Loader, Eto.Wpf", throwOnError: false);
            if (!WebViewInitializationGuard.RuntimeAvailable(loader)) throw PluginI18n.Error("panel.transportUnavailable");
            // Do not subscribe to Eto WebView.DocumentLoading or WebView.OpenNewWindow.
            // On Rhino 8 (.NET 8), Eto.Wpf.WebView2Handler constructs new System.Uri(e.Uri)
            // ahead of our CoreWebView2.NavigationStarting handler. Oversized data:text/html
            // URIs throw UriFormatException, aborting multicast dispatch before NativeWebViewChannel.
            // NativeWebViewChannel enforces navigation and new-window security directly at the
            // CoreWebView2 layer using raw strings (no System.Uri conversion).
            _view = _webViewInitialization.Create(() => new WebView { BrowserContextMenuEnabled = false });
            Content = _view;
        }
        catch (Exception) { /* The native fallback below remains usable without WebView2. */ }
        _channel = new NativeWebViewChannel(_view, _navigation, Receive,
            () => Application.Instance.AsyncInvoke(NativeWebViewInitialized),
            () => Application.Instance.AsyncInvoke(TransportUnavailable), PanelBackground);
        _bootstrapTimeout.Elapsed += (_, _) => { if (!_bootstrap.Ready) TransportUnavailable(); };
        LoadComplete += (_, _) => { if (!_bootstrap.Ready && !_transportFailed) _bootstrapTimeout.Start(); };
        _initialization = InitializeAsync();
        MikiRhino.Plugin.Commands.NativeMcpServer.StatusChanged += McpBridgeChanged;
        RhinoDoc.ActiveDocumentChanged += ActiveDocumentChanged;
        RhinoDoc.EndSaveDocument += DocumentSaved;
        RhinoDoc.CloseDocument += DocumentClosing;
        RhinoApp.Idle += ReconcileSavedDocuments;
        Rhino.Commands.Command.UndoRedo += UndoHistoryChanged;
        // Load the initial document once the native core is ready, bypassing
        // Eto's delayed LoadHtml queue.
    }

    private async Task InitializeAsync()
    {
        var settings = await _settingsStore.LoadAsync().ConfigureAwait(false);
        // Profile names supplied by files are never allowed to bind one endpoint's key to another.
        var endpoint = BoundEndpoint(settings.Endpoint.Kind, settings.Endpoint.BaseUrl, settings.Endpoint.ModelId);
        await UiThread.Run(() => { _settings = settings with { Endpoint = endpoint }; _channel.UpdateBackground(); }).ConfigureAwait(false);
        await SynchronizeMagpieAsync(publish: false).ConfigureAwait(false);
    }

    void Rhino.UI.IPanel.PanelShown(uint documentSerialNumber, Rhino.UI.ShowPanelReason reason)
    {
        if (_disposed) return;
        // Eto.Wpf can reparent its native WebView2 when a docked panel is reopened.
        // Queue recovery after the host's load/layout pass; never navigate an external URL.
        Application.Instance.AsyncInvoke(() =>
        {
            if (_disposed || _transportFailed) return;
            _channel.RefreshVisual();
            if (_channel.IsReady && _bootstrap.TryReopenRecovery(_channel.HasDocument))
            {
                _bootstrapTimeout.Stop();
                LoadPanelDocument();
                if (!_transportFailed && !_bootstrap.Ready) _bootstrapTimeout.Start();
            }
        });
        _ = TrackNativeRequest(RefreshMagpieOnActivationAsync());
    }

    void Rhino.UI.IPanel.PanelHidden(uint documentSerialNumber, Rhino.UI.ShowPanelReason reason) => _bootstrap.PanelHidden();
    void Rhino.UI.IPanel.PanelClosing(uint documentSerialNumber, bool onCloseDocument) { }

    private async void Receive(string json)
    {
        await TrackNativeRequest(ReceiveAsync(json)).ConfigureAwait(false);
    }

    private Task TrackNativeRequest(Task task)
    {
        _nativeRequests.TryAdd(task, 0);
        _ = task.ContinueWith(completed =>
        {
            _nativeRequests.TryRemove(completed, out _);
            _ = completed.Exception;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private async Task ReceiveAsync(string json)
    {
        try
        {
            var documentGeneration = Volatile.Read(ref _constraintDocumentGeneration);
            var (requestId, request) = UiBridgeCodec.ParseRequest(json);
            json = string.Empty;
            if (request is ReadyRequest)
                await UiThread.Run(() => { _bootstrap.MarkReady(); _navigation.MarkReady(); _bootstrapTimeout.Stop(); _webViewInitialization.Complete(); }).ConfigureAwait(false);
            await _initialization.ConfigureAwait(false);
            if (_disposed) return;
            switch (request)
            {
                case OpenExternalUrlRequest external: await OpenExternalUrlAsync(external.Url).ConfigureAwait(false); break;
                case FollowMagpieRequest: await FollowMagpieAsync().ConfigureAwait(false); break;
                case SaveOAuthProfileRequest profile: await SaveOAuthProfileAsync(profile).ConfigureAwait(false); break;
                case OAuthLoginRequest:
                    if (_oauthLoginTask is { IsCompleted: false }) throw MikiRhino.Core.Localization.I18nCatalog.Error("auth.busy");
                    _oauthLoginTask = LoginOAuthAsync(); await _oauthLoginTask.ConfigureAwait(false); break;
                case OAuthLogoutRequest: await LogoutOAuthAsync().ConfigureAwait(false); break;
                case DiscardTestCredentialRequest: DiscardCredentialDraft(); break;
                case SetMcpBridgeAutoStartRequest bridge: await SetMcpAutoStartAsync(bridge.AutoStart).ConfigureAwait(false); break;
                case SetMcpBridgeRequest bridge: await SetMcpAutoStartAsync(bridge.AutoStart).ConfigureAwait(false); break;
                case StartMcpBridgeRequest: await StartMcpBridgeAsync().ConfigureAwait(false); break;
                case StopMcpBridgeRequest: await UiThread.Run(MikiRhino.Plugin.Commands.NativeMcpServer.Stop).ConfigureAwait(false); break;
                case ProbeMagpieGatewayRequest gateway: await ProbeMagpieGatewayAsync(requestId, gateway.BaseUrl).ConfigureAwait(false); break;
                case TestConnectionRequest probe: _connectionTestTask = TestConnectionAsync(requestId, probe); await _connectionTestTask.ConfigureAwait(false); break;
                case UpdateConstraintsRequest constraints: await UpdateConstraintsAsync(constraints, documentGeneration).ConfigureAwait(false); break;
                case ReadyRequest:
                    await SynchronizeMagpieAsync(publish: false).ConfigureAwait(false);
                    await HydrateAsync().ConfigureAwait(false);
                    break;
                case StopRunRequest: await UiThread.Run(CancelRun).ConfigureAwait(false); break;
                case ResolveApprovalRequest approval: await ResolveApprovalAsync(approval).ConfigureAwait(false); break;
                case SendPromptRequest prompt: await StartRunAsync(prompt).ConfigureAwait(false); break;
                case UndoLastTurnRequest: await UndoLastTurnAsync().ConfigureAwait(false); break;
                case CaptureForMarkupRequest capture: await CaptureMarkupAsync(capture).ConfigureAwait(false); break;
                case PreviewDesignOptionRequest option: await HandleDesignOptionAsync(option.SetId, option.OptionId, false).ConfigureAwait(false); break;
                case CommitDesignOptionRequest option: await HandleDesignOptionAsync(option.SetId, option.OptionId, true).ConfigureAwait(false); break;
                case DiscardDesignOptionsRequest options: await HandleDesignOptionAsync(options.SetId, null, false).ConfigureAwait(false); break;
                case ApplyParametersRequest parameters: await ApplyParametersAsync(parameters).ConfigureAwait(false); break;
                case ReloadSkillsRequest: await ReloadSkillsAsync().ConfigureAwait(false); break;
                case SetSkillEnabledRequest toggle: await SetSkillEnabledAsync(toggle).ConfigureAwait(false); break;
                case GhInspectWorkbenchRequest inspect: await TrackWorkbench(InspectWorkbenchAsync(inspect)).ConfigureAwait(false); break;
                case GhDiagnoseNodeRequest diagnose: await TrackWorkbench(DiagnoseWorkbenchAsync(diagnose)).ConfigureAwait(false); break;
                case GhTidyCanvasRequest tidy: await TrackWorkbench(TidyWorkbenchAsync(tidy)).ConfigureAwait(false); break;
                case GhBakeOutputsRequest bake: await TrackWorkbench(BakeWorkbenchAsync(bake)).ConfigureAwait(false); break;
                case GhSaveAsSkillRequest skill: await TrackWorkbench(SaveWorkbenchSkillAsync(skill)).ConfigureAwait(false); break;
                case NewChatRequest: await NewChatAsync().ConfigureAwait(false); break;
                case SetExecutionModeRequest mode: await SetModeAsync(mode.Yolo).ConfigureAwait(false); break;
                case SetThemePreferenceRequest theme: await SetThemePreferenceAsync(theme.Theme).ConfigureAwait(false); break;
                case SaveSettingsRequest settings: await SaveSettingsAsync(settings).ConfigureAwait(false); break;
                case RefreshModelsRequest: await RefreshModelsAsync().ConfigureAwait(false); break;
                case FocusSelectionRequest focus:
                    await UiThread.Run(() => RequireSelectionHost(focus.DocumentId).FocusSelection()).ConfigureAwait(false);
                    break;
                case ClearSelectionRequest clear:
                    await UiThread.Run(() => RequireSelectionHost(clear.DocumentId).ClearSelection()).ConfigureAwait(false);
                    break;
                case FocusObjectRequest focus:
                    await UiThread.Run(() => { RequireHost().ZoomToObjects([Guid.Parse(focus.ObjectId)]); _preview!.Highlight(Guid.Parse(focus.ObjectId)); }).ConfigureAwait(false);
                    break;
                case PreviewDiffRequest preview:
                    await UiThread.Run(() =>
                    {
                        if (_preview is null || _invalidated) return;
                        if (preview.Enabled) { _host!.RequirePreviewUnchanged(); _preview.SetPreview(PreviewItems()); }
                        else _preview.Clear();
                    }).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            var key = error.Data["i18nKey"] as string;
            await ShowErrorAsync(key is not null && (key.StartsWith("panel.", StringComparison.Ordinal) ||
                key.StartsWith("magpie.", StringComparison.Ordinal) || key.StartsWith("auth.", StringComparison.Ordinal)) ? key : "panel.requestFailed").ConfigureAwait(false);
            if (key is not null && (key.StartsWith("auth.", StringComparison.Ordinal) || key.StartsWith("magpie.", StringComparison.Ordinal)))
            {
                try { await HydrateAsync().ConfigureAwait(false); }
                catch (Exception) { /* The original fixed error remains visible if protected storage is unavailable. */ }
            }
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
        // A pasted key is already cleared in WebView. Let its bounded test finish before consuming the native draft.
        if (string.IsNullOrEmpty(request.ApiKey) && _connectionTestTask is { IsCompleted: false } pendingTest)
            await pendingTest.ConfigureAwait(false);
        var staged = _credentialDrafts.Take();
        InvalidatePendingAuthorization();
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await UiThread.Run(RequireIdle).ConfigureAwait(false);
            if (!Enum.TryParse<ProviderKind>(request.ProviderKind, false, out var kind) || !Enum.IsDefined(kind))
                throw PluginI18n.Error("panel.requestFailed");
            var next = BoundEndpoint(kind, request.BaseUrl, request.ModelId);
            if (kind == ProviderKind.MagpieGateway && LocalBridgeEndpoint.Validate(next.BaseUrl).Scheme != Uri.UriSchemeHttp)
                throw MikiRhino.Core.Localization.I18nCatalog.Error("magpie.unsafeEndpoint");
            await PersistSummaryAsync(await UiThread.Run(() => RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0).ConfigureAwait(false)).ConfigureAwait(false);
            string? key = string.IsNullOrEmpty(request.ApiKey) ? staged(next) : request.ApiKey;
            var suppliedKey = !string.IsNullOrEmpty(key);
            request = request with { ApiKey = null };
            try { if (!string.IsNullOrEmpty(key)) await _secrets.SetSecretAsync(next.ProfileId, key).ConfigureAwait(false); }
            finally { key = null; }
            var previousAutoStart = await UiThread.Run(() => _settings.AutoStartMcpBridge).ConfigureAwait(false);
            var settings = await UiThread.Run(() => _settings with { Endpoint = next, Locale = request.Locale,
                AutoStartMcpBridge = request.AutoStartMcpBridge ?? _settings.AutoStartMcpBridge,
                ShowDeveloperDetails = request.ShowDeveloperDetails ?? _settings.ShowDeveloperDetails,
                ArchitecturalMode = request.ArchitecturalMode ?? _settings.ArchitecturalMode,
                OAuthEnabled = suppliedKey ? false : _settings.OAuthEnabled,
                Theme = request.Theme ?? _settings.Theme }).ConfigureAwait(false);
            settings = await CaptureMagpieSelectionAsync(settings).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { _connectionProbe?.Cancel(); _summaryProfiles.Add(_settings.Endpoint.ProfileId); _settings = settings; _models = []; _channel.UpdateBackground(); }).ConfigureAwait(false);
            if (request.AutoStartMcpBridge is { } autoStart && autoStart != previousAutoStart)
                await UiThread.Run(() => MikiRhino.Plugin.Commands.NativeMcpServer.SetAutoStart(autoStart)).ConfigureAwait(false);
            if (kind == ProviderKind.MagpieGateway) await ProbeMagpieGatewayAsync(null, settings.Endpoint.BaseUrl, true).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task SetThemePreferenceAsync(string theme)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Appearance can change during a run; it never changes the active endpoint or safety mode.
            var settings = await UiThread.Run(() => _settings with { Theme = theme }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { _settings = settings; _channel.UpdateBackground(); }).ConfigureAwait(false);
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
            await UiThread.Run(() =>
            {
                _settings = settings;
                if (_safety is not null) _safety.Mode = yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval;
                MikiRhino.Plugin.Commands.NativeMcpServer.SetExecutionMode(yolo);
            }).ConfigureAwait(false);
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
            if (endpoint.Kind == ProviderKind.MagpieGateway)
            {
                await ProbeMagpieGatewayAsync(null, endpoint.BaseUrl, true).ConfigureAwait(false);
                await HydrateAsync().ConfigureAwait(false);
                return;
            }
            // Only this endpoint's credential profile is read; no history is sent by discovery.
            var settings = await UiThread.Run(() => _settings).ConfigureAwait(false);
            using var access = await _credentials.ResolveAsync(settings).ConfigureAwait(false);
            var models = await _router.ListModelsAsync(access.Endpoint).ConfigureAwait(false);
            await UiThread.Run(() => _models = models.Where(model => !ContainsNativeSecret(model.Id) && !ContainsNativeSecret(model.DisplayName))
                .Select(model => new BridgeModelDescriptor(model.Id, model.DisplayName, model.ProviderKind.ToString())).ToArray()).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task HydrateAsync()
    {
        if (_disposed) return;
        var serial = await EnsureHistoryAsync().ConfigureAwait(false);
        var settings = await UiThread.Run(() => _settings).ConfigureAwait(false);
        var key = await _secrets.GetSecretAsync(settings.Endpoint.ProfileId).ConfigureAwait(false);
        var hasKey = !string.IsNullOrEmpty(key);
        key = null;
        var oauth = await OAuthSummaryAsync(settings).ConfigureAwait(false);
        var displayEndpoint = settings.Endpoint;
        var followingMagpie = settings.Endpoint.Kind == ProviderKind.MagpieGateway && !hasKey;
        if (followingMagpie)
        {
            var connection = (await _magpieConnection.ReadAsync().ConfigureAwait(false)).Connection;
            if (connection is not null) displayEndpoint = ProviderAccessCoordinator.ResolveMagpieFileEndpoint(settings, connection);
        }
        await UiThread.Run(() =>
        {
            var document = RhinoDoc.ActiveDoc;
            if (_disposed || !ReferenceEquals(_settings.Endpoint, settings.Endpoint) || (document?.RuntimeSerialNumber ?? 0) != serial) return;
            BindSelectionHost(document);
            if (_host is null || _host.DocumentSerial != serial) ReloadSkills(document);
            var skills = SkillMetadata();
            var summary = _lastHydratedDocument != serial && _summaries.TryGetValue(serial, out var rows)
                ? rows.Select(row => new BridgeSessionSummary(row.Role, row.Text)).ToArray() : null;
            _lastHydratedDocument = serial;
            Emit(new HydratedEvent(settings.Locale, new SettingsSummary(hasKey, settings.Endpoint.Kind.ToString(),
                displayEndpoint.BaseUrl, displayEndpoint.ModelId, AutoStartMcpBridge: settings.AutoStartMcpBridge,
                OAuthProfile: oauth.Profile, OAuthStatus: oauth.Status, MagpieFollowing: followingMagpie,
                ShowDeveloperDetails: settings.ShowDeveloperDetails, ArchitecturalMode: settings.ArchitecturalMode), _models, skills, settings.Yolo,
                document?.Name ?? PluginI18n.Text("panel.documentUnavailable", settings.Locale),
                document?.ModelUnitSystem.ToString() ?? PluginI18n.Text("panel.unitsUnavailable", settings.Locale),
                CanUndoLastTurn(), serial.ToString(System.Globalization.CultureInfo.InvariantCulture), summary,
                _selectionHost?.GetSelectionSummary() ?? SelectionSummary.Empty, _constraints[serial].Rows, _constraints[serial].NeedsReplacement,
                MikiRhino.Plugin.Commands.NativeMcpServer.Status, Theme: settings.Theme));
        }).ConfigureAwait(false);
    }

    private void BindSelectionHost(RhinoDoc? document)
    {
        if (_disposed) return;
        if (_selectionHost?.DocumentSerial == document?.RuntimeSerialNumber) return;
        _selectionHost?.Dispose();
        _selectionHost = document is null ? null : new RhinoCadHost(document.RuntimeSerialNumber, _settings.Locale);
        if (_selectionHost is not { } bound) return;
        bound.MonitorSelection(selection =>
        {
            if (_disposed || !ReferenceEquals(_selectionHost, bound) || _lastHydratedDocument != bound.DocumentSerial ||
                RhinoDoc.ActiveDoc?.RuntimeSerialNumber != bound.DocumentSerial) return;
            try { Emit(new SelectionChangedEvent(selection)); } catch (Exception) { TransportUnavailable(); }
        });
    }

    private RhinoCadHost RequireSelectionHost(string documentId)
    {
        if (!uint.TryParse(documentId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var serial) ||
            _selectionHost?.DocumentSerial != serial || _lastHydratedDocument != serial)
            throw HostMessages.Error("host.documentChanged", _settings.Locale);
        RhinoCadHost.RequireDocument(serial, _settings.Locale);
        return _selectionHost;
    }

    private void ReloadSkills(RhinoDoc? document)
    {
        var builtIn = Path.Combine(Path.GetDirectoryName(typeof(MikiRhinoPanel).Assembly.Location)!, "skills", "builtin");
        var global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "miki-rhino", "skills");
        var project = string.IsNullOrWhiteSpace(document?.Path) ? null : Path.Combine(Path.GetDirectoryName(document.Path)!, ".miki-rhino", "skills");
        var loaded = new SkillLoader().LoadInstallation(Path.GetDirectoryName(builtIn)!, global, project);
        _skills = new SkillCatalog(loaded.Skills, _settings.DisabledSkillIds);
        foreach (var issue in loaded.Errors) Message(issue.GetMessage(_settings.Locale), isError: true);
    }

    private RhinoCadHost RequireHost()
    {
        if (_invalidated) throw PluginI18n.Error("panel.newChatRequired", _settings.Locale);
        var document = RhinoDoc.ActiveDoc ?? throw PluginI18n.Error("panel.noDocument", _settings.Locale);
        if (_host is not null && _host.DocumentSerial != document.RuntimeSerialNumber)
            throw PluginI18n.Error("panel.newChatRequired", _settings.Locale);
        if (_host is null)
        {
            ReloadSkills(document);
            _host = new RhinoCadHost(document.RuntimeSerialNumber, _settings.Locale);
            var serial = document.RuntimeSerialNumber;
            _host.BatchCommitted += (record, changed) => _undo.RecordCommitted(serial, record, changed);
            _preview = new RhinoPreviewConduit(document.RuntimeSerialNumber, _settings.Locale);
            _safety = new SafetyGate(_settings.Yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval, RequestApprovalAsync);
            var cadTools = new InProcessCadTools(_host, _preview, _settings.Locale);
            _options = cadTools.Options;
            _options.Updated += payload => Emit(payload);
            _parameters = new ParameterInteractionController(_host, _preview, cadTools, _skills, _settings.Locale);
            var tools = new ParameterObservingToolRegistry(new SkillToolRegistry(cadTools, _skills, _settings.Locale), ObserveParametersAsync);
            _session = new ModelingSession(_router.GetProvider, _credentials, tools, _safety, skillCatalog: _skills);
        }
        return _host;
    }

    private async Task StartRunAsync(SendPromptRequest request)
    {
        await SynchronizeMagpieAsync().ConfigureAwait(false);
        var requestedSerial = await EnsureHistoryAsync().ConfigureAwait(false);
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        Task run;
        ProviderAccessLease? access = null;
        try
        {
            var settings = await UiThread.Run(() => { RequireIdle(); return _settings; }).ConfigureAwait(false);
            access = await _credentials.ResolveAsync(settings).ConfigureAwait(false);
            run = await UiThread.Run(() =>
            {
                RequireIdle();
                if (request.DocumentId is not null && request.DocumentId != requestedSerial.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    throw HostMessages.Error("host.documentChanged", _settings.Locale);
                RhinoCadHost.RequireDocument(requestedSerial, _settings.Locale);
                if (_constraints[requestedSerial].NeedsReplacement) throw PluginI18n.Error("panel.constraintsUnavailable", _settings.Locale);
                var host = RequireHost();
                host.MonitorPreview(PreviewInvalidated);
                // Freeze the current native selection now, even when the debounced chip has not caught up.
                var selection = request.IncludeSelection ? host.GetSelectionSummary() : SelectionSummary.Empty;
                var markup = ConsumeMarkup(request, host.BoundDocument());
                ClearSpatialInteractions();
                _undo.Begin(host.DocumentSerial);
                _summaryProfiles.Add(_settings.Endpoint.ProfileId);
                _diff.Clear();
                _preview!.ResetDiff();
                Emit(new DiffUpdatedEvent([], [], []));
                _runCancellation = new CancellationTokenSource();
                _runId = Guid.NewGuid();
                _busy = true;
                try
                {
                    Emit(new RunStateChangedEvent(true));
                    // Only synchronous tools marshal onto Rhino's thread. The docked WebView never moves.
                    _runTask = Task.Run(() => RunTurnAsync(request, host.DocumentSerial, selection, markup, access.Endpoint));
                    return _runTask;
                }
                catch
                {
                    _runCancellation.Dispose();
                    _runCancellation = null;
                    _busy = false;
                    Emit(new RunStateChangedEvent(false, "failed"));
                    throw;
                }
            }).ConfigureAwait(false);
        }
        catch { access?.Dispose(); throw; }
        finally { _configurationLock.Release(); }
        try { await run.ConfigureAwait(false); }
        finally { access.Dispose(); }
    }

    private async Task RunTurnAsync(SendPromptRequest request, uint documentSerial, SelectionSummary selection, ViewportMarkupAttachment? markup, ProviderEndpointConfig endpoint)
    {
        var pendingText = new ConcurrentQueue<HostToUiEvent>();
        var outcome = "failed";
        try
        {
            var setup = await UiThread.Run(() =>
            {
                var host = RequireHost();
                if (host.DocumentSerial != documentSerial) throw HostMessages.Error("host.documentChanged", _settings.Locale);
                host.RequirePreviewUnchanged();
                var document = host.GetSnapshot();
                return (Document: document, Settings: _settings with { Endpoint = endpoint }, Session: _session!, Constraints: _constraints[documentSerial].ForRun(), Token: _runCancellation!.Token, RunId: _runId, Prompt: ExpandPrompt(request, selection));
            }).ConfigureAwait(false);
            var events = new ModelingSessionEvents
            {
                TextDelta = (id, text) => pendingText.Enqueue(new StreamDeltaEvent(id, text)),
                MessageCommitted = (id, message) =>
                {
                    if (message.Role == ChatRole.Tool) return;
                    var text = message.Role == ChatRole.User ? request.Text : string.Concat(message.Content.OfType<TextPart>().Select(part => part.Text));
                    var translated = new MessageCommittedEvent(new BridgeChatMessage(id, message.Role.ToString().ToLowerInvariant(), text));
                    if (message.Role == ChatRole.Assistant) pendingText.Enqueue(translated); else QueueEvent(translated, setup.RunId);
                },
                ToolStarted = (id, name) => QueueEvent(new ToolActivityEvent(id, name, "running", ""), setup.RunId),
                ToolCompleted = (id, name, result) =>
                {
                    var image = result.ViewportImageBase64 is null ? null : "data:image/png;base64," + result.ViewportImageBase64;
                    if (image is not null && !UiBridgeCodec.IsViewportImage(image)) image = null;
                    QueueEvent(new ToolActivityEvent(id, name, result.Success ? "done" : "error", PluginI18n.Text(result.Success ? "panel.toolDone" : "panel.toolError", setup.Settings.Locale), image), setup.RunId);
                    _ = UpdateDiffAsync(result, setup.Token);
                },
                MetricsUpdated = metrics => QueueEvent(Metrics(metrics), setup.RunId)
            };
            var result = await setup.Session.RunAsync(setup.Prompt, setup.Settings.Endpoint, setup.Document,
                new ModelingRunOptions(ArchitecturalMode: request.ArchitecturalMode, EnablePromptCaching: true, Locale: setup.Settings.Locale,
                    ParametricMode: request.ParametricMode, Constraints: setup.Constraints, ProgressiveSkillDiscovery: true, YoloMode: setup.Settings.Yolo), events, setup.Token, markup).ConfigureAwait(false);
            outcome = result.Outcome;
            await UiThread.Run(() =>
            {
                if (outcome == "completed" && !setup.Token.IsCancellationRequested && !_invalidated)
                {
                    _host!.RequirePreviewUnchanged();
                    // Complete messages are available at this point; do not expose secret fragments split across deltas.
                    while (pendingText.TryDequeue(out var message)) if (message is not StreamDeltaEvent) Emit(message);
                    PublishPlan();
                }
                else
                {
                    outcome = setup.Token.IsCancellationRequested ? "cancelled" : outcome;
                    _invalidated = true;
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { outcome = "cancelled"; }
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
                    if (outcome != "completed" || _invalidated)
                    {
                        if (outcome == "completed") outcome = "cancelled";
                        _invalidated = true;
                        _options?.Invalidate();
                        _diff.Clear();
                        _preview?.Dispose();
                        // Session has stopped. Never reuse approvals or history derived from stale geometry.
                        _session?.Clear();
                        Emit(new DiffUpdatedEvent([], [], []));
                        Message(PluginI18n.Text("panel.interrupted", _settings.Locale), isError: true);
                    }
                }
                finally
                {
                    foreach (var approval in _approvals.Values) approval.TrySetCanceled();
                    _approvals.Clear();
                    _runCancellation?.Dispose();
                    _runCancellation = null;
                    _busy = false;
                    _undo.Complete(outcome == "completed" && !_invalidated, RhinoDoc.ActiveDoc?.NextUndoRecordSerialNumber ?? 0);
                    Emit(new RunStateChangedEvent(false, outcome, CanUndoLastTurn()));
                }
            }).ConfigureAwait(false);
            await PersistSummaryAsync(documentSerial).ConfigureAwait(false);
        }
    }

    private string ExpandPrompt(SendPromptRequest request, SelectionSummary selection)
    {
        var skill = _skills.ResolveSlashInvocation(request.Text)?.Skill ?? _skills.GetBySlashCommand(request.SlashCommand);
        if (skill is not null) _session?.SkillActivation?.Activate(skill.Id);
        var guidance = skill?.BodyMarkdown;
        var prompt = guidance is null ? request.Text : PluginI18n.Text("panel.skillGuidance", _settings.Locale) + "\n" + guidance + "\n\n" +
            PluginI18n.Text("panel.userRequest", _settings.Locale) + "\n" + request.Text;
        return SelectionPromptContext.Prepend(prompt, selection, request.IncludeSelection, _settings.Locale);
    }

    private async Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await UiThread.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_invalidated) throw PluginI18n.Error("panel.newChatRequired", _settings.Locale);
            _host!.RequirePreviewUnchanged();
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
        if (_invalidated || _runCancellation?.IsCancellationRequested != false)
        {
            completion.TrySetCanceled();
            return;
        }
        _host!.RequirePreviewUnchanged();
        if (request.Approved && request.Mode == "preview")
        {
            _preview?.SetPreview(PreviewItems());
            Message(PluginI18n.Text("panel.previewCurrent", _settings.Locale));
            return;
        }
        completion.TrySetResult(request.Approved);
    });

    private async Task UpdateDiffAsync(ToolCallResult result, CancellationToken runToken)
    {
        try
        {
            await UiThread.Run(() =>
            {
                if (_disposed || !_busy || _invalidated || runToken.IsCancellationRequested || _runCancellation?.Token != runToken) return;
                _diff.Apply(result);
                BridgeDiffItem[] Items(PreviewKind kind) => _diff.Items.Where(item => item.Kind == kind)
                    .Select(item => new BridgeDiffItem(item.ObjectId.ToString(), item.ObjectId.ToString())).ToArray();
                Emit(new DiffUpdatedEvent(Items(PreviewKind.Add), Items(PreviewKind.Modify), Items(PreviewKind.Delete)));
            }).ConfigureAwait(false);
        }
        catch (Exception) { await ShowErrorAsync("panel.requestFailed").ConfigureAwait(false); }
    }

    private IReadOnlyList<PreviewItem> PreviewItems() => _diff.Items;

    private bool CanUndoLastTurn()
    {
        var doc = RhinoDoc.ActiveDoc;
        return !_busy && !_invalidated && doc is not null && _host?.DocumentSerial == doc.RuntimeSerialNumber &&
            !doc.UndoActive && !doc.RedoActive && _undo.CanUndo(doc.RuntimeSerialNumber, doc.CurrentUndoRecordSerialNumber,
                doc.NextUndoRecordSerialNumber, doc.UndoRecordingEnabled);
    }

    private void UndoHistoryChanged(object? sender, UndoRedoEventArgs args)
    {
        if (_disposed) return;
        if (_performingUndo)
        {
            if (args.IsEndUndo) _observedUndo = args.UndoSerialNumber;
            if (args.IsBeforeBeginRecording || args.IsBeginRecording || args.IsBeforeEndRecording || args.IsEndRecording ||
                args.IsBeginRedo || args.IsEndRedo || args.IsPurgeRecord) _undo.Invalidate();
            return;
        }
        // Rhino 8 events lack a document ID. Unowned events from ANY document invalidate conservatively.
        if (_host?.OwnsTransaction == true && !args.IsBeginUndo && !args.IsEndUndo && !args.IsBeginRedo && !args.IsEndRedo && !args.IsPurgeRecord)
        {
            if (args.IsEndRecording) _undo.ObserveRecordEnded(args.UndoSerialNumber);
            return;
        }
        _undo.Invalidate();
        Application.Instance.AsyncInvoke(() => { if (!_disposed) Emit(new RunStateChangedEvent(_busy)); });
    }

    private async Task UndoLastTurnAsync()
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        uint serial = 0;
        try
        {
            await UiThread.Run(() =>
            {
                RequireIdle();
                if (!CanUndoLastTurn())
                {
                    _undo.Invalidate(); Emit(new RunStateChangedEvent(false));
                    throw PluginI18n.Error("panel.undoUnavailable", _settings.Locale);
                }
                var doc = RhinoCadHost.RequireDocument(_host!.DocumentSerial, _settings.Locale);
                _host.RequirePreviewUnchanged(); serial = doc.RuntimeSerialNumber;
                // Remove the old model context and mutation observer before intentional native undo events.
                ResetModelingContext();
                _performingUndo = true;
                try
                {
                    var result = _undo.Undo(serial, doc.CurrentUndoRecordSerialNumber, doc.NextUndoRecordSerialNumber, doc.UndoRecordingEnabled, expected =>
                    {
                        if (RhinoDoc.ActiveDoc != doc || doc.CurrentUndoRecordSerialNumber != 0 || doc.UndoActive || doc.RedoActive) return false;
#if RHINO9
                        if (doc.GetUndoRecords().FirstOrDefault()?.SerialNumber != expected) return false;
#endif
                        _observedUndo = 0;
                        var expectedGenerated = doc.NextUndoRecordSerialNumber;
                        var undone = doc.Undo();
                        var generated = doc.CurrentUndoRecordSerialNumber;
                        if (generated != 0 && generated == expectedGenerated) doc.EndUndoRecord(generated);
                        return undone && _observedUndo == expected && doc.CurrentUndoRecordSerialNumber == 0;
                    });
                    var text = PluginI18n.Text(result > 0 ? "panel.undoCompleted" : "panel.undoIncomplete", _settings.Locale);
                    Message(text, isError: result <= 0);
                    if (_summaries.TryGetValue(serial, out var rows)) rows.Add(new("assistant", text));
                }
                catch (Exception)
                {
                    var text = PluginI18n.Text("panel.undoIncomplete", _settings.Locale);
                    Message(text, isError: true);
                    if (_summaries.TryGetValue(serial, out var rows)) rows.Add(new("assistant", text));
                }
                finally
                {
                    _performingUndo = false; _undo.Invalidate();
                    _diff.Clear(); Emit(new DiffUpdatedEvent([], [], []));
                    Emit(new RunStateChangedEvent(false, "idle")); doc.Views.Redraw();
                }
            }).ConfigureAwait(false);
            await PersistSummaryAsync(serial).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private void ResetModelingContext()
    {
        ClearSpatialInteractions(); _parameters = null; _options = null;
        SetWorkbench(GhWorkbenchState.Unavailable((RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _session?.Clear(); _session = null; _safety = null;
        _preview?.Dispose(); _preview = null; _host?.Dispose(); _host = null;
        _invalidated = false; _runId = Guid.NewGuid();
    }

    private async Task ReloadSkillsAsync()
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await UiThread.Run(() =>
            {
                RequireIdle(); _undo.Invalidate(); ResetModelingContext();
                _diff.Clear(); Emit(new DiffUpdatedEvent([], [], []));
                Message(PluginI18n.Text("panel.skillsReloaded", _settings.Locale));
            }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task<string[]> HistorySecretsAsync()
    {
        var profiles = await UiThread.Run(() => _summaryProfiles.Append(_settings.Endpoint.ProfileId).Distinct(StringComparer.Ordinal).ToArray()).ConfigureAwait(false);
        var secrets = new List<string>();
        foreach (var profile in profiles)
        {
            var secret = await _secrets.GetSecretAsync(profile).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(secret)) secrets.Add(secret);
        }
        return secrets.Concat(_credentials.GetRedactionValues()).Distinct(StringComparer.Ordinal).ToArray();
    }

    private async Task<uint> EnsureHistoryAsync()
    {
        await _historyLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = await UiThread.Run(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                var serial = doc?.RuntimeSerialNumber ?? 0;
                return (Serial: serial, Path: doc?.Path ?? "", Existing: _summaries.GetValueOrDefault(serial)?.ToArray());
            }).ConfigureAwait(false);
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            var rows = target.Existing is not null ? SessionHistoryStore.Sanitize(target.Existing, secrets) :
                string.IsNullOrWhiteSpace(target.Path) ? [] : await _historyStore.LoadAsync(target.Path, secrets).ConfigureAwait(false);
            await UiThread.Run(() =>
            {
                _constraints[target.Serial] = _constraints.TryGetValue(target.Serial, out var constraints)
                    ? constraints with { Rows = DesignConstraint.Snapshot(constraints.Rows, secrets) } :
                    string.IsNullOrWhiteSpace(target.Path) ? new DocumentConstraints([]) : _constraintStore.Open(target.Path, secrets);
                _summaries[target.Serial] = _summaries.TryGetValue(target.Serial, out var current)
                    ? SessionHistoryStore.Sanitize(current, secrets).ToList() : rows.ToList(); _summaryPaths[target.Serial] = target.Path;
                // Open documents are bounded by Rhino; release summary memory for closed documents.
                foreach (var serial in _summaries.Keys.Where(serial => serial != target.Serial && RhinoDoc.FromRuntimeSerialNumber(serial) is null).ToArray())
                { _constraints.Remove(serial); _summaries.Remove(serial); _summaryPaths.Remove(serial); }
            }).ConfigureAwait(false);
            Array.Clear(secrets);
            return target.Serial;
        }
        finally { _historyLock.Release(); }
    }

    private async Task PersistSummaryAsync(uint serial, string? savedPath = null, SessionSummaryEntry[]? savedRows = null)
    {
        await _historyLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = savedRows is not null ? (Path: savedPath, Rows: savedRows) :
                await UiThread.Run(() => (Path: _summaryPaths.GetValueOrDefault(serial), Rows: _summaries.GetValueOrDefault(serial)?.ToArray())).ConfigureAwait(false);
            if (target.Rows is null) return;
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            try
            {
                var sanitized = SessionHistoryStore.Sanitize(target.Rows, secrets);
                await UiThread.Run(() =>
                {
                    // Redact memory before IO, even if saving fails or a credential is replaced afterwards.
                    if (_summaries.TryGetValue(serial, out var rows) && rows.SequenceEqual(target.Rows)) _summaries[serial] = sanitized.ToList();
                }).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(target.Path)) await _historyStore.SaveAsync(target.Path, sanitized, secrets).ConfigureAwait(false);
            }
            finally { Array.Clear(secrets); }
        }
        catch (Exception) { await ShowErrorAsync("panel.historySaveFailed").ConfigureAwait(false); }
        finally { _historyLock.Release(); }
    }

    private void DocumentSaved(object? sender, DocumentSaveEventArgs args)
    {
        if (_disposed) return;
        var target = SessionSaveTarget.Capture(args.DocumentSerialNumber, args.FileName, args.Document?.Path, args.ExportSelected);
        if (target is null || !_summaries.TryGetValue(target.DocumentSerial, out var rows)) return;
        // EndSaveDocument can precede the final rename/path update. Retain this document's target and summary for reconciliation.
        _pendingSummarySaves[target.DocumentSerial] = (target, rows.ToArray());
    }

    private void ReconcileSavedDocuments(object? sender, EventArgs args)
    {
        if (_disposed || _pendingSummarySaves.Count == 0 || Rhino.Commands.Command.InCommand()) return;
        foreach (var serial in _pendingSummarySaves.Keys.ToArray()) ReconcileSavedDocument(serial, RhinoDoc.FromRuntimeSerialNumber(serial));
    }

    private void DocumentClosing(object? sender, DocumentEventArgs args)
    {
        // Save As followed immediately by Close can precede Idle. Use the closing document, never the newly active one.
        if (!_disposed)
        {
            ReconcileSavedDocument(args.DocumentSerialNumber, args.Document);
            if (_selectionHost?.DocumentSerial == args.DocumentSerialNumber)
            {
                _selectionHost.Dispose(); _selectionHost = null;
                Emit(new SelectionChangedEvent(SelectionSummary.Empty));
            }
        }
    }

    private void ReconcileSavedDocument(uint serial, RhinoDoc? document)
    {
        if (!_pendingSummarySaves.Remove(serial, out var pending)) return;
        var path = pending.Target.Confirm(document?.RuntimeSerialNumber ?? 0, document?.Path);
        if (path is null || !File.Exists(path)) return; // Copies, exports and autosaves do not change the bound document path.
        _summaryPaths[serial] = path;
        if (_constraints.TryGetValue(serial, out var constraints))
        {
            try { _constraintStore.PersistConfirmedSave(path, constraints); }
            catch (Exception) { _ = ShowErrorAsync("panel.constraintsSaveFailed"); }
        }
        var rows = _summaries.TryGetValue(serial, out var current) ? current.ToArray() : pending.Rows;
        // Capture before Close/ActiveDocumentChanged can evict runtime state or select another document.
        _ = PersistSummaryAsync(serial, path, rows);
    }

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
                _undo.Invalidate();
                var serial = RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0;
                ClearSpatialInteractions(); _parameters = null; _options = null;
                _summaries[serial] = [];
                _lastHydratedDocument = null;
                _session?.Clear();
                _session = null;
                _runId = Guid.NewGuid();
                _host?.Dispose();
                _host = null;
                _preview?.Dispose();
                _preview = null;
                _safety = null;
                _invalidated = false;
                _diff.Clear();
                Emit(new DiffUpdatedEvent([], [], []));
                Emit(new RunStateChangedEvent(false, "idle"));
            }).ConfigureAwait(false);
            await PersistSummaryAsync(await UiThread.Run(() => RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0).ConfigureAwait(false)).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private void RequireIdle()
    {
        if (_busy) throw PluginI18n.Error("panel.busy", _settings.Locale);
    }
    private void CancelRun()
    {
        _parameterRequests.CancelPending();
        Interlocked.Increment(ref _optionGeneration);
        _runCancellation?.Cancel();
    }

    private void PreviewInvalidated()
    {
        if (_disposed || _invalidated) return;
        ClearSpatialInteractions();
        _invalidated = true;
        _undo.Invalidate();
        CancelRun();
        foreach (var approval in _approvals.Values) approval.TrySetCanceled();
        _approvals.Clear();
        if (!_busy) _session?.Clear();
        var invalidatedHost = _host;
        var invalidatedPreview = _preview;
        // Do not redraw or dispose geometry from inside a native object mutation callback.
        Application.Instance.AsyncInvoke(() =>
        {
            if (_disposed || !_invalidated || !ReferenceEquals(_host, invalidatedHost)) return;
            _diff.Clear();
            invalidatedPreview?.Dispose();
            Emit(new DiffUpdatedEvent([], [], []));
            Emit(new RunStateChangedEvent(_busy));
            Message(PluginI18n.Text("panel.previewStale", _settings.Locale), isError: true);
        });
    }

    private void ActiveDocumentChanged(object? sender, DocumentEventArgs args)
    {
        if (_disposed) return;
        ClearSpatialInteractions();
        Interlocked.Increment(ref _constraintDocumentGeneration);
        _connectionProbe?.Cancel();
        BindSelectionHost(RhinoDoc.ActiveDoc);
        Emit(new SelectionChangedEvent(SelectionSummary.Empty));
        _undo.Invalidate();
        if (_host is not null && RhinoDoc.ActiveDoc?.RuntimeSerialNumber != _host.DocumentSerial) PreviewInvalidated();
        _ = TrackNativeRequest(HydrateAfterDocumentChangeAsync());
    }
    private async Task HydrateAfterDocumentChangeAsync()
    {
        try { await _initialization.ConfigureAwait(false); if (!_disposed) await HydrateAsync().ConfigureAwait(false); }
        catch (Exception) { await ShowErrorAsync("panel.requestFailed").ConfigureAwait(false); }
    }

    private void QueueEvent(HostToUiEvent message, Guid runId) => Application.Instance.AsyncInvoke(() =>
    {
        if (_disposed || runId != _runId || _host?.DocumentSerial != RhinoDoc.ActiveDoc?.RuntimeSerialNumber) return;
        try { Emit(message); } catch (Exception) { TransportUnavailable(); }
    });
    private static MetricsUpdatedEvent Metrics(ModelingRunMetrics value) => new(value.InputTokens, value.OutputTokens,
        value.CachedInputTokens, (int)Math.Min(int.MaxValue, value.CallsWithUsage), (int)Math.Min(int.MaxValue, value.CallsWithoutUsage), value.WallTimeMs);
    private string NextId() => "host-" + Interlocked.Increment(ref _sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
    private void Emit(HostToUiEvent message)
    {
        if (message is MessageCommittedEvent committed)
            message = committed with { Message = committed.Message with { Text = _credentials.Redact(committed.Message.Text) } };
        if (message is MessageCommittedEvent { Message: { Role: "user" or "assistant" } chat } && !string.IsNullOrWhiteSpace(chat.Text) &&
            _summaries.TryGetValue(RhinoDoc.ActiveDoc?.RuntimeSerialNumber ?? 0, out var rows))
        {
            // This projection deliberately cannot receive tools, plans, images, settings or approval payloads.
            rows.Add(new(chat.Role, chat.Text));
            if (rows.Count > SessionHistoryStore.MaximumEntries) rows.RemoveRange(0, rows.Count - SessionHistoryStore.MaximumEntries);
        }
        if (!_disposed && _channel.IsReady) _channel.Send(UiBridgeCodec.SerializeEvent(NextId(), message));
    }
    private void Message(string text, bool isError = false) => Emit(new MessageCommittedEvent(new BridgeChatMessage(NextId(), "system", text, isError)));
    private Task ShowErrorAsync(string key) => UiThread.Run(() => { if (!_disposed) Message(PluginI18n.Text(key, _settings.Locale), true); });
    private void TransportUnavailable()
    {
        if (_transportFailed || _disposed) return;
        _transportFailed = true;
        _bootstrapTimeout.Stop();
        CancelRun();
        if (!_disposed)
        {
            // A failed browser cannot render its own error page. Keep the panel docked
            // and use native controls, including when WebView construction itself failed.
            Content = new Panel
            {
                Padding = new Eto.Drawing.Padding(20),
                Content = new Label
                {
                    Text = PluginI18n.Text("panel.transportUnavailable", "en") + "\n\n" + PluginI18n.Text("panel.transportUnavailable", "zh-CN"),
                    Wrap = WrapMode.Word
                }
            };
        }
    }

    private void NativeWebViewInitialized()
    {
        if (_disposed || _transportFailed) return;
        _channel.UpdateBackground();
        if (_bootstrap.TryInitializationRetry()) LoadPanelDocument();
    }

    private void LoadPanelDocument()
    {
        if (_disposed || _transportFailed || _view is null || !_channel.IsReady) return;
        try
        {
            var html = EmbeddedHtml();
            _channel.NavigateToHtml(html);
        }
        catch (Exception) { TransportUnavailable(); }
    }

    private System.Drawing.Color PanelBackground()
    {
        var dark = _settings.Theme == "dark";
        if (_settings.Theme == "system")
        {
            try
            {
                dark = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
            }
            catch (Exception) { dark = false; }
        }
        return dark ? System.Drawing.Color.FromArgb(13, 17, 20) : System.Drawing.Color.FromArgb(242, 245, 249);
    }

    internal static string EmbeddedHtml() => EmbeddedPanelDocument.Read(typeof(MikiRhinoPanel).Assembly);

    private sealed class EtoUiSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => Application.Instance.AsyncInvoke(() => callback(state));
        public override void Send(SendOrPostCallback callback, object? state) => Application.Instance.Invoke(() => callback(state));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _webViewInitialization.Detach();
            _bootstrapTimeout.Stop();
            _bootstrapTimeout.Dispose();
            MikiRhino.Plugin.Commands.NativeMcpServer.StatusChanged -= McpBridgeChanged;
            _magpieDiscoveryLifetime.Cancel();
            _magpieProbe?.Cancel();
            _connectionProbe?.Cancel();
            _oauthLoginCancellation?.Cancel();
            DiscardCredentialDraft();
            ClearSpatialInteractions();
            CancelRun();
            _selectionHost?.Dispose(); _selectionHost = null;
            RhinoDoc.ActiveDocumentChanged -= ActiveDocumentChanged;
            RhinoDoc.EndSaveDocument -= DocumentSaved;
            RhinoDoc.CloseDocument -= DocumentClosing;
            RhinoApp.Idle -= ReconcileSavedDocuments;
            _pendingSummarySaves.Clear();
            Rhino.Commands.Command.UndoRedo -= UndoHistoryChanged;
            _channel.Dispose();
            if (!ReferenceEquals(Content, _view)) _view?.Dispose();
            var pending = _parameterTasks.Keys.Concat(_optionTasks.Keys).Concat(_workbenchTasks.Keys).Concat(_runTask is null ? [] : new[] { _runTask })
                .Append(_initialization)
                .Concat(_oauthLoginTask is null ? [] : new[] { _oauthLoginTask })
                .Concat(_nativeRequests.Keys)
                .Where(task => !task.IsCompleted).ToArray();
            if (pending.Length == 0) DisposeServices();
            else _ = Task.WhenAll(pending).ContinueWith(_ => Application.Instance.AsyncInvoke(DisposeServices), TaskScheduler.Default);
        }
        base.Dispose(disposing);
    }

    private void DisposeServices()
    {
        try { _preview?.Dispose(); }
        finally { try { _host?.Dispose(); } finally { _router.Dispose(); _oauthFlow.Dispose(); _oauthTokens.Dispose(); _magpieDiscoveryLifetime.Dispose(); } }
    }
}
