using System.Diagnostics;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers;

public readonly record struct ConnectionProbeResult(bool Ok, int LatencyMs, int ModelCount, IReadOnlyList<ModelDescriptor>? Models = null);

public static class ProviderConnectionProbe
{
    // Probe only the first bounded model-discovery page. Return validated identifiers, never remote errors or headers.
    public static async Task<ConnectionProbeResult> TestAsync(ProviderEndpointConfig candidate, ProviderEndpointConfig saved,
        string? suppliedKey, ISecretStore secrets, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        try
        {
            if (suppliedKey is null && ModelProviderRouter.GetEndpointFingerprint(candidate) == ModelProviderRouter.GetEndpointFingerprint(saved))
                suppliedKey = await secrets.GetSecretAsync(saved.ProfileId, token).ConfigureAwait(false);
            using var request = ProviderHttp.Request(candidate, candidate.Kind, HttpMethod.Get, "models", suppliedKey,
                defaultPrefix: candidate.Kind == ProviderKind.Gemini ? "v1beta" : "v1");
            using var client = HardenedHttpClientFactory.Create();
            using var response = await ProviderHttp.SendAsync(client, request, token).ConfigureAwait(false);
            const int maximumBytes = 256 * 1024;
            if (response.Content.Headers.ContentLength > maximumBytes) return Failed();
            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var bytes = new byte[maximumBytes + 1];
            var length = await stream.ReadAtLeastAsync(bytes.AsMemory(), bytes.Length, throwOnEndOfStream: false, token).ConfigureAwait(false);
            if (length > maximumBytes) return Failed();
            using var json = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 12 });
            var gemini = candidate.Kind == ProviderKind.Gemini;
            if (!json.RootElement.TryGetProperty(gemini ? "models" : "data", out var models) ||
                models.ValueKind != JsonValueKind.Array || models.GetArrayLength() > 4096 ||
                models.EnumerateArray().Any(m => string.IsNullOrWhiteSpace(ProviderHttp.String(m, gemini ? "name" : "id"))))
                return Failed();
            var safe = new List<ModelDescriptor>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models.EnumerateArray())
            {
                var id = ProviderHttp.String(model, gemini ? "name" : "id")!;
                if (id.Length > 256 || id.Any(char.IsControl) || !ids.Add(id) ||
                    !string.IsNullOrEmpty(suppliedKey) && id.Contains(suppliedKey, StringComparison.Ordinal)) return Failed();
                safe.Add(new(id, id, null, candidate.Kind));
            }
            return new(true, (int)watch.ElapsedMilliseconds, safe.Count, safe.AsReadOnly());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return Failed(); }
        ConnectionProbeResult Failed() => new(false, (int)watch.ElapsedMilliseconds, 0);
    }
}
