using MikiRhino.Core.Configuration;
using MikiRhino.Core.Sessions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Providers;
using MikiRhino.Providers.Discovery;
using MikiRhino.Core.Security;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private readonly DocumentConstraintStore _constraintStore;
    private readonly Dictionary<uint, DocumentConstraints> _constraints = [];
    private CancellationTokenSource? _connectionProbe;
    private Task? _connectionTestTask;
    private long _constraintDocumentGeneration;

    private async Task TestConnectionAsync(string requestId, TestConnectionRequest request)
    {
        using var lifetime = new CancellationTokenSource();
        var generation = Interlocked.Increment(ref _credentialDraftGeneration);
        if (!string.IsNullOrEmpty(request.ApiKey)) _credentialDrafts.Clear();
        var saved = await UiThread.Run(() =>
        {
            _connectionProbe?.Cancel();
            _connectionProbe = lifetime;
            return _settings;
        }).ConfigureAwait(false);
        try
        {
            ConnectionProbeResult result = default;
            ProviderEndpointConfig? candidate = null;
            string? suppliedKey = request.ApiKey;
            try
            {
                var kind = Enum.Parse<ProviderKind>(request.ProviderKind);
                candidate = BoundEndpoint(kind, request.BaseUrl, request.ModelId);
                if (string.IsNullOrEmpty(suppliedKey)) suppliedKey = _credentialDrafts.Peek(candidate);
                if (kind == ProviderKind.MagpieGateway)
                {
                    using var access = string.IsNullOrEmpty(suppliedKey) ? await _credentials.ResolveAsync(saved with { Endpoint = candidate }, lifetime.Token).ConfigureAwait(false) : null;
                    var endpoint = access?.Endpoint ?? candidate;
                    if (LocalBridgeEndpoint.Validate(endpoint.BaseUrl).Scheme != Uri.UriSchemeHttp) throw new InvalidOperationException();
                    var key = suppliedKey ?? await _credentials.GetSecretAsync(endpoint.ProfileId, lifetime.Token).ConfigureAwait(false);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var probe = await MagpieGatewayDiscovery.ProbeAsync(endpoint.BaseUrl, ct: lifetime.Token, apiKey: key).ConfigureAwait(false);
                    result = new(probe.Reachable, (int)watch.ElapsedMilliseconds, probe.Models.Count,
                        probe.Models.Select(model => new MikiRhino.Providers.Contracts.ModelDescriptor(model.Id, model.Id, null, kind, model.Group, model.Strategy)).ToArray());
                }
                else if (string.IsNullOrEmpty(suppliedKey) && ProviderAccessCoordinator.UsesOAuth(saved, candidate))
                {
                    using var access = await _credentials.ResolveAsync(saved with { Endpoint = candidate }, lifetime.Token).ConfigureAwait(false);
                    var key = await _credentials.GetSecretAsync(access.Endpoint.ProfileId, lifetime.Token).ConfigureAwait(false);
                    result = await ProviderConnectionProbe.TestAsync(candidate, saved.Endpoint, key, _secrets, lifetime.Token).ConfigureAwait(false);
                }
                else result = await ProviderConnectionProbe.TestAsync(candidate, saved.Endpoint, suppliedKey, _secrets, lifetime.Token).ConfigureAwait(false);
            }
            catch (InvalidOperationException) { /* Report a fixed local validation message. */ }
            await UiThread.Run(() =>
            {
                if (_disposed || lifetime.IsCancellationRequested || generation != Volatile.Read(ref _credentialDraftGeneration)) return;
                if (result.Ok && candidate is not null && !string.IsNullOrEmpty(suppliedKey)) _credentialDrafts.Stage(candidate, suppliedKey);
                var message = ConnectionTestedEvent.LocalizedMessage(result.Ok, _settings.Locale);
                if (_channel.IsReady) _channel.Send(UiBridgeCodec.SerializeEvent(requestId,
                    new ConnectionTestedEvent(result.Ok, result.LatencyMs, result.ModelCount, message,
                        result.Models?.Select(model => new BridgeModelDescriptor(model.Id, model.DisplayName, model.ProviderKind.ToString(), model.Group, model.MagpieLabel)).ToArray())));
            }).ConfigureAwait(false);
        }
        finally
        {
            await UiThread.Run(() => { if (ReferenceEquals(_connectionProbe, lifetime)) _connectionProbe = null; }).ConfigureAwait(false);
        }
    }

    private async Task UpdateConstraintsAsync(UpdateConstraintsRequest request, long documentGeneration)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var secrets = await HistorySecretsAsync().ConfigureAwait(false);
            try
            {
                await UiThread.Run(() =>
                {
                    RequireIdle();
                    if (_disposed || Volatile.Read(ref _constraintDocumentGeneration) != documentGeneration)
                        throw PluginI18n.Error("panel.requestFailed", _settings.Locale);
                    var document = RequireSelectionHost(request.DocumentId).BoundDocument();
                    var rows = DesignConstraint.Snapshot(request.Constraints, secrets);
                    // A WebView edit cannot attest a compliance measurement. Preserve a verdict only for an unchanged rule.
                    var current = _constraints[document.RuntimeSerialNumber];
                    var prior = current.Rows;
                    rows = rows.Select(row => row with { Status = prior.FirstOrDefault(p => p.Id == row.Id &&
                        p.Label == row.Label && p.RuleText == row.RuleText)?.Status ?? "Unknown" }).ToArray();
                    _constraints[document.RuntimeSerialNumber] = _constraintStore.Replace(document.Path, current, rows, secrets, request.ReplaceUnreadable);
                    Emit(new ConstraintsUpdatedEvent(request.DocumentId, rows));
                }).ConfigureAwait(false);
            }
            finally { Array.Clear(secrets); }
        }
        catch
        {
            await UiThread.Run(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (!_disposed && doc is not null && request.DocumentId == doc.RuntimeSerialNumber.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    {
                    var state = _constraints.GetValueOrDefault(doc.RuntimeSerialNumber);
                    Emit(new ConstraintsUpdatedEvent(request.DocumentId, state?.Rows ?? [], state?.NeedsReplacement == true));
                }
            }).ConfigureAwait(false);
            throw;
        }
        finally { _configurationLock.Release(); }
    }
}
