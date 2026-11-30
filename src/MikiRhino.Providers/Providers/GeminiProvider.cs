using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Providers;

public sealed class GeminiProvider : IModelProvider, IDisposable
{
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private bool _disposed;

    public GeminiProvider(HttpClient? httpClient = null)
    {
        _client = httpClient ?? HardenedHttpClientFactory.Create();
        _ownsClient = httpClient is null;
    }

    public ProviderKind Kind => ProviderKind.Gemini;

    public async Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(
        ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var models = new List<ModelDescriptor>();
        var pages = new HashSet<string>(StringComparer.Ordinal);
        string? page = null;
        do
        {
            using var request = ProviderHttp.Request(config, Kind, HttpMethod.Get, "models", apiKey,
                defaultPrefix: "v1beta", query: page is null ? null : "pageToken=" + Uri.EscapeDataString(page));
            using var response = await ProviderHttp.SendAsync(_client, request, cancellationToken).ConfigureAwait(false);
            using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            ValidateResponse(json.RootElement);
            foreach (var model in ProviderHttp.Array(json.RootElement, "models"))
            {
                var name = ProviderHttp.String(model, "name");
                if (!string.IsNullOrEmpty(name) && ProviderHttp.Array(model, "supportedGenerationMethods")
                    .Any(method => method.ValueKind == JsonValueKind.String && method.GetString() == "generateContent"))
                    models.Add(new(name, ProviderHttp.String(model, "displayName") ?? name, null, Kind));
            }
            page = ProviderHttp.String(json.RootElement, "nextPageToken");
            if (!string.IsNullOrEmpty(page) && !pages.Add(page)) throw I18nCatalog.Error("provider.invalidResponse");
        } while (!string.IsNullOrEmpty(page));
        return models;
    }

    public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(
        ProviderEndpointConfig config, string? apiKey, ChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(config.ModelId) || request.MaxOutputTokens <= 0)
            throw I18nCatalog.Error("provider.invalidRequest");
        var model = config.ModelId.StartsWith("models/", StringComparison.Ordinal) ? config.ModelId[7..] : config.ModelId;
        var action = request.Stream ? "streamGenerateContent" : "generateContent";
        using var message = ProviderHttp.Request(config, Kind, HttpMethod.Post,
            $"models/{Uri.EscapeDataString(model)}:{action}", apiKey, BuildBody(request),
            defaultPrefix: "v1beta", query: request.Stream ? "alt=sse" : null);
        using var response = await ProviderHttp.SendAsync(_client, message, cancellationToken).ConfigureAwait(false);
        var toolIndex = 0;
        string? reason = null;
        if (!request.Stream)
        {
            using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            foreach (var delta in Parse(json.RootElement, ref toolIndex, ref reason))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return delta;
            }
        }
        else
        {
            await using var stream = await ProviderHttp.OpenStreamAsync(response, cancellationToken).ConfigureAwait(false);
            await foreach (var item in SseStreamReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false))
            {
                if (item.Event == "error") throw I18nCatalog.Error("provider.invalidResponse");
                if (item.Data == "[DONE]") break;
                using var json = ProviderHttp.Json(item.Data);
                foreach (var delta in Parse(json.RootElement, ref toolIndex, ref reason))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return delta;
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(reason)) throw I18nCatalog.Error("provider.incompleteStream");
        yield return new CompletedReason(reason);
    }

    private static object BuildBody(ChatCompletionRequest request)
    {
        var system = new List<object>();
        if (!string.IsNullOrEmpty(request.SystemPrompt)) system.Add(new { text = request.SystemPrompt });
        var contents = new List<object>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var message in request.Messages)
        {
            var parts = new List<object>();
            foreach (var part in message.Content)
            {
                if (message.Role == ChatRole.System)
                {
                    if (part is not TextPart instruction) throw I18nCatalog.Error("provider.invalidRequest");
                    system.Add(new { text = instruction.Text });
                    continue;
                }
                switch (part)
                {
                    case TextPart text: parts.Add(new { text = text.Text }); break;
                    case ImageDataPart image: parts.Add(new { inlineData = new { mimeType = image.MediaType, data = image.Base64Data } }); break;
                    case ToolUsePart call:
                        names[call.Id] = call.Name;
                        parts.Add(new { functionCall = new { id = call.Id, name = call.Name, args = Arguments(call.ArgumentsJson) }, thoughtSignature = call.ThoughtSignature });
                        break;
                    case ToolResultPart result:
                        if (!names.TryGetValue(result.ToolCallId, out var name)) throw I18nCatalog.Error("provider.invalidRequest");
                        parts.Add(new { functionResponse = new { id = result.ToolCallId, name,
                            response = new Dictionary<string, string> { [result.IsError ? "error" : "result"] = result.Content } } });
                        break;
                    default: throw I18nCatalog.Error("provider.invalidRequest");
                }
            }
            if (message.Role != ChatRole.System)
                contents.Add(new { role = message.Role == ChatRole.Assistant ? "model" : "user", parts });
        }
        return new
        {
            systemInstruction = system.Count == 0 ? null : new { parts = system },
            contents,
            tools = request.Tools is not { Count: > 0 } ? null : new[] { new { functionDeclarations = request.Tools.Select(tool => new { name = tool.Name, description = tool.Description, parameters = tool.Parameters }) } },
            generationConfig = new { maxOutputTokens = request.MaxOutputTokens }
        };
    }

    private static JsonElement Arguments(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidRequest");
            return json.RootElement.Clone();
        }
        catch (JsonException) { throw I18nCatalog.Error("provider.invalidRequest"); }
    }

    private static List<ChatStreamDelta> Parse(JsonElement root, ref int toolIndex, ref string? reason)
    {
        ValidateResponse(root);
        var deltas = new List<ChatStreamDelta>();
        var candidate = ProviderHttp.Array(root, "candidates").FirstOrDefault();
        if (candidate.ValueKind == JsonValueKind.Object)
        {
            if (candidate.TryGetProperty("content", out var content))
                foreach (var part in ProviderHttp.Array(content, "parts"))
                {
                    if (ProviderHttp.String(part, "text") is { Length: > 0 } text) deltas.Add(new TextDelta(text));
                    if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("functionCall", out var call)) continue;
                    var name = ProviderHttp.String(call, "name");
                    if (string.IsNullOrWhiteSpace(name)) throw I18nCatalog.Error("provider.invalidResponse");
                    var args = call.TryGetProperty("args", out var input) ? input : JsonSerializer.SerializeToElement(new { });
                    if (args.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidResponse");
                    var id = ProviderHttp.String(call, "id");
                    deltas.Add(new ToolCallDelta(toolIndex, string.IsNullOrEmpty(id) ? $"gemini-{toolIndex}" : id, name, args.GetRawText(), ProviderHttp.String(part, "thoughtSignature")));
                    toolIndex++;
                }
            if (ProviderHttp.String(candidate, "finishReason") is { Length: > 0 } finish && finish != "FINISH_REASON_UNSPECIFIED")
                reason = finish;
        }
        if (root.TryGetProperty("promptFeedback", out var feedback) &&
            ProviderHttp.String(feedback, "blockReason") is { Length: > 0 } block && block != "BLOCK_REASON_UNSPECIFIED")
            reason ??= block;
        if (root.TryGetProperty("usageMetadata", out var usage))
        {
            var observed = new ChatUsage(ProviderHttp.Count(usage, "promptTokenCount"),
                ProviderHttp.Count(usage, "candidatesTokenCount"), ProviderHttp.Count(usage, "cachedContentTokenCount"));
            if (observed != new ChatUsage()) deltas.Add(new UsageDelta(observed));
        }
        return deltas;
    }

    private static void ValidateResponse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _))
            throw I18nCatalog.Error("provider.invalidResponse");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsClient) _client.Dispose();
    }
}
