using MikiRhino.Core.Configuration;
using MikiRhino.Core.Sessions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Providers;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private readonly DocumentConstraintStore _constraintStore;
    private readonly Dictionary<uint, DocumentConstraints> _constraints = [];
    private CancellationTokenSource? _connectionProbe;
    private long _constraintDocumentGeneration;

    private async Task TestConnectionAsync(string requestId, TestConnectionRequest request)
    {
        using var lifetime = new CancellationTokenSource();
        var saved = await UiThread.Run(() =>
        {
            _connectionProbe?.Cancel();
            _connectionProbe = lifetime;
            return _settings.Endpoint;
        }).ConfigureAwait(false);
        try
        {
            ConnectionProbeResult result = default;
            try
            {
                var kind = Enum.Parse<ProviderKind>(request.ProviderKind);
                var endpoint = BoundEndpoint(kind, request.BaseUrl, request.ModelId);
                result = await ProviderConnectionProbe.TestAsync(endpoint, saved, request.ApiKey, _secrets, lifetime.Token).ConfigureAwait(false);
            }
            catch (InvalidOperationException) { /* Report a fixed local validation message. */ }
            await UiThread.Run(() =>
            {
                if (_disposed || lifetime.IsCancellationRequested) return;
                var message = ConnectionTestedEvent.LocalizedMessage(result.Ok, _settings.Locale);
                if (_channel.IsReady) _channel.Send(UiBridgeCodec.SerializeEvent(requestId,
                    new ConnectionTestedEvent(result.Ok, result.LatencyMs, result.ModelCount, message)));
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
