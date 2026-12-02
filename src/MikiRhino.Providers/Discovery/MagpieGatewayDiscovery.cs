using System.Net.Http.Headers;
using System.Text.Json;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Discovery;

public sealed record MagpieDiscoveredModel(string Id, string? Group = null, string? Strategy = null);
public sealed record MagpieGatewayProbeResult(bool Reachable, string NormalizedBaseUrl, IReadOnlyList<MagpieDiscoveredModel> Models, string? ErrorKey,
    bool IdentifiesMagpie = false);

public static class MagpieGatewayDiscovery
{
    public const string DefaultBaseUrl = "http://127.0.0.1:8787/v1";
    public const int MaximumResponseBytes = 1024 * 1024;

    public static async Task<MagpieGatewayProbeResult> ProbeAsync(string? baseUrl, HttpMessageInvoker? http = null, CancellationToken ct = default, string? apiKey = null)
    {
        ct.ThrowIfCancellationRequested();
        if (apiKey is not null && (apiKey.Length > 4096 || apiKey.Any(char.IsControl)))
            return new(false, "", [], "magpie.invalidApiKey");
        string normalized;
        try { normalized = LocalBridgeEndpoint.Validate(baseUrl ?? DefaultBaseUrl).AbsoluteUri.TrimEnd('/'); }
        catch (InvalidOperationException) { return new(false, "", [], "magpie.unsafeEndpoint"); }
        if (ContainsCredential(normalized, apiKey)) return new(false, "", [], "magpie.unsafeEndpoint");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        using var owned = http is null ? new HttpMessageInvoker(HardenedHttpClientFactory.CreateHandler(), disposeHandler: true) : null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, normalized + "/models");
            request.Headers.Accept.ParseAdd("application/json");
            if (!string.IsNullOrWhiteSpace(apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            // Invoker avoids HttpClient's default whole-body buffering. A supplied client uses headers-only mode too.
            using var response = await SendAsync(http ?? owned!, request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return Failed("magpie.unreachable");
            if (response.Content.Headers.ContentLength > MaximumResponseBytes) return Failed("magpie.responseTooLarge");
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            var bytes = new byte[MaximumResponseBytes + 1];
            var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, timeout.Token).AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
            if (length > MaximumResponseBytes) return Failed("magpie.responseTooLarge");
            using var document = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 12 });
            if (!document.RootElement.TryGetProperty("data", out var models) || models.ValueKind != JsonValueKind.Array || models.GetArrayLength() > 4096)
                return Failed("magpie.invalidResponse");
            var result = new List<MagpieDiscoveredModel>();
            var identifiesMagpie = response.Headers.Server.Any(value => MagpieName(value.Product?.Name)) ||
                new[] { "service", "name", "provider" }.Any(name => document.RootElement.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String && MagpieName(value.GetString()));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models.EnumerateArray())
            {
                if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("id", out var id) || !Text(id, 256) ||
                    string.IsNullOrWhiteSpace(id.GetString()) || !ids.Add(id.GetString()!)) return Failed("magpie.invalidResponse");
                if (!Metadata(model, "group", out var group) || !Metadata(model, "strategy", out var strategy)) return Failed("magpie.invalidResponse");
                if (ContainsCredential(id.GetString(), apiKey) || ContainsCredential(group, apiKey) || ContainsCredential(strategy, apiKey))
                    return Failed("magpie.invalidResponse");
                result.Add(new(id.GetString()!, group, strategy));
                identifiesMagpie |= model.TryGetProperty("owned_by", out var owner) && owner.ValueKind == JsonValueKind.String && MagpieName(owner.GetString());
            }
            return new(true, normalized, result.AsReadOnly(), null, identifiesMagpie);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (OperationCanceledException) { return Failed("magpie.timeout"); }
        catch (Exception error) when (error is HttpRequestException or IOException) { return Failed("magpie.unreachable"); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return Failed("magpie.invalidResponse"); }
        MagpieGatewayProbeResult Failed(string key) => new(false, normalized, [], key);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpMessageInvoker http, HttpRequestMessage request, CancellationToken ct)
    {
        var pending = http is HttpClient client ? client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct) : http.SendAsync(request, ct);
        try { return await pending.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            // An injected transport may ignore cancellation; dispose any late response without extending the deadline.
            _ = pending.ContinueWith(completed =>
            {
                if (completed.IsCompletedSuccessfully) completed.Result.Dispose();
                else _ = completed.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    private static bool Text(JsonElement value, int max) => value.ValueKind == JsonValueKind.String &&
        value.GetString()!.Length <= max && !value.GetString()!.Any(char.IsControl);
    private static bool MagpieName(string? value) => value?.Equals("magpie", StringComparison.OrdinalIgnoreCase) == true ||
        value?.StartsWith("magpie/", StringComparison.OrdinalIgnoreCase) == true || value?.StartsWith("magpie-", StringComparison.OrdinalIgnoreCase) == true;
    private static bool ContainsCredential(string? value, string? apiKey) => !string.IsNullOrEmpty(apiKey) &&
        value?.Contains(apiKey, StringComparison.Ordinal) == true;
    private static bool Metadata(JsonElement model, string name, out string? value)
    {
        value = null;
        if (!model.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null) return true;
        if (!Text(property, 256)) return false;
        value = property.GetString();
        return true;
    }
}
