using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;

namespace MikiRhino.Providers.Discovery;

// Only safe endpoint/model metadata crosses out of discovery; credentials remain in the native reader.
public sealed record MagpieAutoDiscoveryResult(ProviderEndpointConfig Endpoint,
    IReadOnlyList<MagpieDiscoveredModel> Models, bool UsesConnectionFile, string? ModelSelectionSourceFingerprint = null);

public sealed class MagpieAutoDiscovery(MagpieConnectionReader reader, ISecretStore secrets, HttpMessageInvoker? http = null)
{
    public static TimeSpan MaximumDuration { get; } = TimeSpan.FromMilliseconds(1400);
    private static readonly string[] Candidates = [MagpieGatewayDiscovery.DefaultBaseUrl,
        "http://127.0.0.1:8080/v1", "http://127.0.0.1:8000/v1", "http://127.0.0.1:3000/v1"];

    public async Task<MagpieAutoDiscoveryResult?> DiscoverAsync(WorkspaceSettings settings,
        CancellationToken ct = default, bool probeGateway = true)
    {
        ct.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(MaximumDuration);
        var token = deadline.Token;
        try
        {
            if (settings.OAuthEnabled || !EligibleEndpoint(settings.Endpoint) ||
                !string.IsNullOrEmpty(await secrets.GetSecretAsync(settings.Endpoint.ProfileId, token).ConfigureAwait(false))) return null;
            var file = await reader.ReadAsync(token).ConfigureAwait(false);
            if (file.Connection is { } connection)
            {
                var source = ProviderAccessCoordinator.MagpieSelectionSource(connection.BaseUrl, connection.Model);
                return new(ProviderAccessCoordinator.ResolveMagpieFileEndpoint(settings, connection), [], true,
                    ProviderAccessCoordinator.HasMagpieSelection(settings, connection.BaseUrl, source) ? source : null);
            }
            // Invalid/unsafe files may hold required credentials; never downgrade to anonymous access.
            if (file.Status != MagpieConnectionReadStatus.Missing || !probeGateway) return null;
            var pending = Candidates.Select(Probe).ToList();
            try
            {
                while (pending.Count > 0)
                {
                    var completed = await Task.WhenAny(pending).WaitAsync(token).ConfigureAwait(false);
                    pending.Remove(completed);
                    var result = await completed.ConfigureAwait(false);
                    if (result is null) continue;
                    var source = ProviderAccessCoordinator.MagpieSelectionSource(result.NormalizedBaseUrl);
                    var keepSelection = ProviderAccessCoordinator.HasMagpieSelection(settings, result.NormalizedBaseUrl, source) &&
                        result.Models.Any(model => model.Id == settings.Endpoint.ModelId);
                    return new(new(ProviderKind.MagpieGateway, result.NormalizedBaseUrl, keepSelection ? settings.Endpoint.ModelId : result.Models[0].Id,
                        allowMissingKeyForLoopback: true), result.Models, false, keepSelection ? source : null);
                }
            }
            finally
            {
                deadline.Cancel();
                foreach (var task in pending)
                    _ = task.ContinueWith(done => { _ = done.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }

        async Task<MagpieGatewayProbeResult?> Probe(string url)
        {
            var result = await MagpieGatewayDiscovery.ProbeAsync(url, http, token).ConfigureAwait(false);
            return result.Reachable && result.Models.Count > 0 &&
                (url == MagpieGatewayDiscovery.DefaultBaseUrl || result.IdentifiesMagpie) ? result : null;
        }
    }

    private static bool EligibleEndpoint(ProviderEndpointConfig endpoint) => endpoint.Kind == ProviderKind.MagpieGateway ||
        endpoint.Kind == ProviderKind.OpenAiCompatible && endpoint.BaseUrl.TrimEnd('/') == "https://api.openai.com/v1" &&
        string.IsNullOrWhiteSpace(endpoint.ModelId);
}
