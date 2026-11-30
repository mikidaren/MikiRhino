using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;

namespace MikiRhino.Providers.Http;

public static class HardenedHttpClientFactory
{
    public static HttpClientHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false
    };

    public static HttpClient Create() => new(CreateHandler(), disposeHandler: true)
    {
        Timeout = TimeSpan.FromMinutes(5)
    };
}

internal static class ProviderHttp
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static HttpRequestMessage Request(
        ProviderEndpointConfig config, ProviderKind expectedKind, HttpMethod method,
        string resource, string? apiKey, object? body = null, string? defaultPrefix = null,
        string? query = null)
    {
        if (config.Kind != expectedKind) throw I18nCatalog.Error("provider.invalidRequest");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (!config.AllowMissingKeyForLoopback || !EndpointValidator.IsLoopback(config.BaseUri))
                throw I18nCatalog.Error("provider.keyRequired");
        }
        else if (apiKey.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw I18nCatalog.Error("provider.invalidRequest");

        var path = config.BaseUri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0 && defaultPrefix is not null) path = "/" + defaultPrefix.Trim('/');
        var uri = new UriBuilder(config.BaseUri)
        {
            Path = path + "/" + resource.TrimStart('/'),
            Query = query ?? ""
        }.Uri;
        var message = new HttpRequestMessage(method, uri);
        foreach (var header in config.Headers) message.Headers.Add(header.Key, header.Value);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            if (expectedKind == ProviderKind.Anthropic) message.Headers.Add("x-api-key", apiKey);
            else if (expectedKind == ProviderKind.Gemini) message.Headers.Add("x-goog-api-key", apiKey);
            else message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }
        if (expectedKind == ProviderKind.Anthropic) message.Headers.Add("anthropic-version", "2023-06-01");
        if (body is not null) message.Content = JsonContent.Create(body, options: JsonOptions);
        return message;
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw I18nCatalog.Error("provider.httpError");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw I18nCatalog.Error("provider.httpError");
        }
        if (response.IsSuccessStatusCode) return response;
        var error = I18nCatalog.Error("provider.httpError");
        error.Data["statusCode"] = (int)response.StatusCode;
        response.Dispose();
        throw error;
    }

    public static JsonDocument Json(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { throw I18nCatalog.Error("provider.invalidResponse"); }
    }

    public static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception error) when (error is HttpRequestException or IOException ||
            error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw I18nCatalog.Error("provider.invalidResponse");
        }
    }

    public static async Task<Stream> OpenStreamAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try { return await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or IOException ||
            error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw I18nCatalog.Error("provider.incompleteStream");
        }
    }

    public static string? String(JsonElement value, string property)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var item)
            && item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    public static long? Count(JsonElement value, string property)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var item)
            && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var count) && count >= 0
            ? count : null;

    public static IEnumerable<JsonElement> Array(JsonElement value, string property)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var item)
            && item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : [];
}
