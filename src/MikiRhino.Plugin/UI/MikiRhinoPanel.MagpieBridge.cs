using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Commands;
using MikiRhino.Providers.Discovery;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private CancellationTokenSource? _magpieProbe;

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
            try
            {
                var settings = await UiThread.Run(() => _settings).ConfigureAwait(false);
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
                if (syncSavedModels) _models = result.Models.Select(model => new BridgeModelDescriptor(model.Id, model.Id,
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
