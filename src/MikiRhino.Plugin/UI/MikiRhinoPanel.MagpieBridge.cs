using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Commands;
using MikiRhino.Providers.Discovery;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private CancellationTokenSource? _magpieProbe;
    private readonly CancellationTokenSource _magpieDiscoveryLifetime = new();
    private long _lastAutomaticMagpieProbe;

    private async Task<WorkspaceSettings> CaptureMagpieSelectionAsync(WorkspaceSettings desired)
    {
        var previous = await UiThread.Run(() => _settings).ConfigureAwait(false);
        return await _credentials.CaptureMagpieModelSelectionAsync(desired, previous).ConfigureAwait(false);
    }

    private async Task RefreshMagpieOnActivationAsync()
    {
        await _initialization.ConfigureAwait(false);
        if (!_disposed) await SynchronizeMagpieAsync(forceProbe: true).ConfigureAwait(false);
    }

    private async Task SynchronizeMagpieAsync(bool publish = true, bool probeGateway = true, bool forceProbe = false)
    {
        var ct = _magpieDiscoveryLifetime.Token;
        var refresh = false;
        var changed = false;
        try
        {
            await _configurationLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var snapshot = await UiThread.Run(() => _disposed || _busy ? null : _settings).ConfigureAwait(false);
                if (snapshot is null) return;
                // Reopening the panel and sending a message always re-read the small connection file.
                // Failed port discovery is throttled so ordinary interactions never repeatedly wait.
                var now = Environment.TickCount64;
                var allowProbe = probeGateway && (forceProbe || !_credentials.HasDiscoveredGateway(snapshot.Endpoint)) &&
                    (forceProbe || _lastAutomaticMagpieProbe == 0 || now - _lastAutomaticMagpieProbe >= 10_000);
                if (allowProbe) _lastAutomaticMagpieProbe = now;
                var discovery = new MagpieAutoDiscovery(_magpieConnection, _secrets);
                var found = await discovery.DiscoverAsync(snapshot, ct, allowProbe).ConfigureAwait(false);
                if (found is null) return;
                var discoveredEndpoint = BoundEndpoint(ProviderKind.MagpieGateway, found.Endpoint.BaseUrl, found.Endpoint.ModelId);
                var endpointChanged = snapshot.Endpoint.Kind != discoveredEndpoint.Kind || snapshot.Endpoint.BaseUrl != discoveredEndpoint.BaseUrl || snapshot.Endpoint.ModelId != discoveredEndpoint.ModelId;
                // Preserve the identity of an unchanged selection so concurrent hydration/model
                // refreshes are not mistaken for stale responses by the publication guards.
                var endpoint = endpointChanged ? discoveredEndpoint : snapshot.Endpoint;
                changed = endpointChanged || snapshot.MagpieModelSourceFingerprint != found.ModelSelectionSourceFingerprint;
                var next = snapshot with { Endpoint = endpoint, OAuthEnabled = false, MagpieModelSourceFingerprint = found.ModelSelectionSourceFingerprint };
                ct.ThrowIfCancellationRequested();
                if (changed) await _settingsStore.SaveAsync(next, ct).ConfigureAwait(false);
                await UiThread.Run(() =>
                {
                    if (_disposed || ct.IsCancellationRequested) return;
                    _credentials.UseDiscoveredGateway(found);
                    _settings = next;
                    if (changed) { InvalidatePendingAuthorization(); _models = []; }
                    if (found.Models.Count > 0) _models = found.Models.Select(model => new BridgeModelDescriptor(model.Id, model.Id,
                        ProviderKind.MagpieGateway.ToString(), model.Group, model.Strategy)).ToArray();
                    refresh = found.UsesConnectionFile && (changed || _models.Count == 0);
                }).ConfigureAwait(false);
            }
            finally { _configurationLock.Release(); }
            if (changed && publish) await HydrateAsync().ConfigureAwait(false);
            if (refresh) _ = TrackNativeRequest(RefreshAutomaticMagpieModelsAsync());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        { /* Discovery is optional; the selected provider and ordinary chat remain usable. */ }
    }

    private async Task RefreshAutomaticMagpieModelsAsync()
    {
        try
        {
            var endpoint = await UiThread.Run(() => _disposed ? null : _settings.Endpoint).ConfigureAwait(false);
            if (endpoint?.Kind != ProviderKind.MagpieGateway) return;
            await ProbeMagpieGatewayAsync(null, endpoint.BaseUrl, true).ConfigureAwait(false);
            if (await UiThread.Run(() => !_disposed && ReferenceEquals(_settings.Endpoint, endpoint)).ConfigureAwait(false))
                await HydrateAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or IOException)
        { /* Automatic model refresh never interrupts modeling or opens a dialog. */ }
    }

    private void McpBridgeChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        var status = NativeMcpServer.Status;
        Emit(new McpBridgeStatusUpdatedEvent(status.Running, status.AutoStart, status.EndpointUrl, status.ActiveDocumentName, status.Pid));
    }

    private async Task SetMcpAutoStartAsync(bool autoStart)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = await UiThread.Run(() => _settings with { AutoStartMcpBridge = autoStart }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { if (_disposed) return; _settings = settings; NativeMcpServer.SetAutoStart(autoStart); }).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private Task StartMcpBridgeAsync() => UiThread.Run(() =>
    {
        var document = RhinoDoc.ActiveDoc ?? throw PluginI18n.Error("panel.noDocument", _settings.Locale);
        NativeMcpServer.StartWhenReady(document);
    });

    private async Task ProbeMagpieGatewayAsync(string? requestId, string? baseUrl, bool syncSavedModels = false)
    {
        using var lifetime = new CancellationTokenSource();
        await UiThread.Run(() => { _magpieProbe?.Cancel(); _magpieProbe = lifetime; }).ConfigureAwait(false);
        try
        {
            MagpieGatewayProbeResult result;
            string? modelId = null;
            var following = false;
            var settings = await UiThread.Run(() => _settings).ConfigureAwait(false);
            try
            {
                var endpoint = BoundEndpoint(ProviderKind.MagpieGateway, baseUrl ?? MagpieGatewayDiscovery.DefaultBaseUrl, settings.Endpoint.ModelId);
                using var access = await _credentials.ResolveAsync(settings with { Endpoint = endpoint }, lifetime.Token).ConfigureAwait(false);
                following = access.FollowingMagpie;
                modelId = access.Endpoint.ModelId;
                var key = await _credentials.GetSecretAsync(access.Endpoint.ProfileId, lifetime.Token).ConfigureAwait(false);
                result = await MagpieGatewayDiscovery.ProbeAsync(access.Endpoint.BaseUrl, ct: lifetime.Token, apiKey: key).ConfigureAwait(false);
            }
            catch (InvalidOperationException error)
            {
                var key = error.Data["i18nKey"] as string;
                result = new(false, "", [], key?.StartsWith("magpie.", StringComparison.Ordinal) == true ? key : "magpie.connectionInvalid");
            }
            await UiThread.Run(() =>
            {
                if (_disposed || lifetime.IsCancellationRequested) return;
                // An automatic result belongs to the exact selection that launched it; it must not repaint a newer provider.
                if (syncSavedModels && (_settings.Endpoint.Kind != ProviderKind.MagpieGateway || !ReferenceEquals(_settings.Endpoint, settings.Endpoint))) return;
                if (syncSavedModels)
                    _models = result.Models.Select(model => new BridgeModelDescriptor(model.Id, model.Id,
                    ProviderKind.MagpieGateway.ToString(), model.Group, model.Strategy)).ToArray();
                if (_channel.IsReady) _channel.Send(UiBridgeCodec.SerializeEvent(requestId ?? NextId(), new MagpieGatewayProbedEvent(
                    result.Reachable, result.NormalizedBaseUrl, result.Models.Select(model => new MagpieGatewayModel(model.Id, model.Group, model.Strategy)).ToArray(), result.ErrorKey, modelId, following)));
            }).ConfigureAwait(false);
        }
        finally
        {
            await UiThread.Run(() => { if (ReferenceEquals(_magpieProbe, lifetime)) _magpieProbe = null; }).ConfigureAwait(false);
        }
    }
}
