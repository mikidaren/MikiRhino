using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Providers;

public sealed class OpenAiCompatibleProvider : IModelProvider, IDisposable
{
    private readonly HttpClient client;
    private readonly bool ownsClient;
    public OpenAiCompatibleProvider(HttpClient? httpClient = null) : this(ProviderKind.OpenAiCompatible, httpClient) { }
    internal OpenAiCompatibleProvider(ProviderKind kind, HttpClient? httpClient)
    {
        Kind = kind;
        ownsClient = httpClient is null;
        client = httpClient ?? HardenedHttpClientFactory.Create();
    }
    public ProviderKind Kind { get; }

    public async Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default)
    {
        using var request = ProviderHttp.Request(config, Kind, HttpMethod.Get, "models", apiKey);
        using var response = await ProviderHttp.SendAsync(client, request, cancellationToken).ConfigureAwait(false);
        using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var root = json.RootElement;
        if (Get(root, "data").ValueKind != JsonValueKind.Array || Get(root, "error").ValueKind != JsonValueKind.Undefined)
            throw I18nCatalog.Error("provider.invalidResponse");
        var models = new List<ModelDescriptor>();
        foreach (var model in ProviderHttp.Array(root, "data"))
        {
            if (Get(model, "tool_call").ValueKind == JsonValueKind.False) continue;
            var id = ProviderHttp.String(model, "id");
            if (string.IsNullOrWhiteSpace(id)) throw I18nCatalog.Error("provider.invalidResponse");
            var label = ProviderHttp.String(model, "magpie_label");
            models.Add(new(id, label ?? ProviderHttp.String(model, "display_name") ?? id,
                Get(model, "tool_call").ValueKind == JsonValueKind.True ? true : null, Kind,
                ProviderHttp.String(model, "group"), label));
        }
        return models;
    }

    public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey, ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var message = ProviderHttp.Request(config, Kind, HttpMethod.Post, "chat/completions", apiKey, BuildBody(config, request));
        using var response = await ProviderHttp.SendAsync(client, message, cancellationToken).ConfigureAwait(false);
        if (!request.Stream)
        {
            using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            var deltas = ParseResponse(json.RootElement, false).ToArray();
            if (!deltas.OfType<CompletedReason>().Any()) throw I18nCatalog.Error("provider.invalidResponse");
            foreach (var delta in deltas) { cancellationToken.ThrowIfCancellationRequested(); yield return delta; }
            yield break;
        }
        string? reason = null;
        var done = false;
        await using var stream = await ProviderHttp.OpenStreamAsync(response, cancellationToken).ConfigureAwait(false);
        await foreach (var item in SseStreamReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Event == "error") throw I18nCatalog.Error("provider.invalidResponse");
            if (item.Data.Trim() == "[DONE]") { done = true; break; }
            if (string.IsNullOrWhiteSpace(item.Data)) continue;
            using var json = ProviderHttp.Json(item.Data);
            foreach (var delta in ParseResponse(json.RootElement, true))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (delta is CompletedReason completed) reason = completed.Reason;
                else yield return delta;
            }
        }
        if (!done || reason is null) throw I18nCatalog.Error("provider.incompleteStream");
        cancellationToken.ThrowIfCancellationRequested();
        yield return new CompletedReason(reason);
    }

    private static object BuildBody(ProviderEndpointConfig config, ChatCompletionRequest request)
    {
        if (request is null || request.Messages is null || request.Messages.Count == 0 ||
            request.MaxOutputTokens <= 0 || string.IsNullOrWhiteSpace(config.ModelId))
            throw I18nCatalog.Error("provider.invalidRequest");
        var messages = new List<object>();
        if (!string.IsNullOrEmpty(request.SystemPrompt)) messages.Add(new { role = "system", content = request.SystemPrompt });
        foreach (var message in request.Messages)
        {
            if (message?.Content is null) throw I18nCatalog.Error("provider.invalidRequest");
            if (message.Role == ChatRole.Tool)
            {
                foreach (var part in message.Content)
                {
                    if (part is not ToolResultPart result || string.IsNullOrWhiteSpace(result.ToolCallId))
                        throw I18nCatalog.Error("provider.invalidRequest");
                    messages.Add(new { role = "tool", tool_call_id = result.ToolCallId, content = result.Content });
                }
                continue;
            }
            var role = message.Role switch { ChatRole.System => "system", ChatRole.User => "user", ChatRole.Assistant => "assistant", _ => throw I18nCatalog.Error("provider.invalidRequest") };
            var content = new List<object>();
            var calls = new List<object>();
            foreach (var part in message.Content)
            {
                switch (part)
                {
                    case TextPart text: content.Add(new { type = "text", text = text.Text }); break;
                    case ImageDataPart image when message.Role == ChatRole.User:
                        content.Add(new { type = "image_url", image_url = new { url = $"data:{image.MediaType};base64,{image.Base64Data}" } }); break;
                    case ToolUsePart tool when message.Role == ChatRole.Assistant:
                        if (string.IsNullOrWhiteSpace(tool.Id) || string.IsNullOrWhiteSpace(tool.Name)) throw I18nCatalog.Error("provider.invalidRequest");
                        ValidateArguments(tool.ArgumentsJson);
                        calls.Add(new { id = tool.Id, type = "function", function = new { name = tool.Name, arguments = tool.ArgumentsJson } }); break;
                    default: throw I18nCatalog.Error("provider.invalidRequest");
                }
            }
            var value = new Dictionary<string, object?> { ["role"] = role,
                ["content"] = message.Content.OfType<ImageDataPart>().Any() ? content : string.Concat(message.Content.OfType<TextPart>().Select(part => part.Text)) };
            if (calls.Count > 0) value["tool_calls"] = calls;
            messages.Add(value);
        }
        var body = new Dictionary<string, object> { ["model"] = config.ModelId, ["messages"] = messages, ["max_tokens"] = request.MaxOutputTokens, ["stream"] = request.Stream };
        if (request.Stream) body["stream_options"] = new { include_usage = true };
        if (request.Tools is { Count: > 0 }) body["tools"] = request.Tools.Select(tool =>
        {
            if (string.IsNullOrWhiteSpace(tool.Name) || tool.Parameters.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidRequest");
            return new { type = "function", function = new { name = tool.Name, description = tool.Description, parameters = tool.Parameters } };
        }).ToArray();
        return body;
    }

    private static IEnumerable<ChatStreamDelta> ParseResponse(JsonElement root, bool streaming)
    {
        if (Get(root, "choices").ValueKind != JsonValueKind.Array || Get(root, "error").ValueKind != JsonValueKind.Undefined)
            throw I18nCatalog.Error("provider.invalidResponse");
        string? reason = null;
        foreach (var choice in ProviderHttp.Array(root, "choices"))
        {
            if (ProviderHttp.Count(choice, "index") is > 0) continue;
            var message = Get(choice, streaming ? "delta" : "message");
            if (ProviderHttp.String(message, "content") is { Length: > 0 } text) yield return new TextDelta(text);
            var ordinal = 0;
            foreach (var call in ProviderHttp.Array(message, "tool_calls"))
            {
                var index = streaming ? ProviderHttp.Count(call, "index") : ordinal;
                if (index is null or > int.MaxValue) throw I18nCatalog.Error("provider.invalidResponse");
                var function = Get(call, "function");
                yield return new ToolCallDelta((int)index, ProviderHttp.String(call, "id"),
                    ProviderHttp.String(function, "name"), ProviderHttp.String(function, "arguments") ?? "");
                ordinal++;
            }
            reason = ProviderHttp.String(choice, "finish_reason") ?? reason;
        }
        var usage = Get(root, "usage");
        var observed = new ChatUsage(ProviderHttp.Count(usage, "prompt_tokens"), ProviderHttp.Count(usage, "completion_tokens"),
            ProviderHttp.Count(Get(usage, "prompt_tokens_details"), "cached_tokens"));
        if (observed != new ChatUsage()) yield return new UsageDelta(observed);
        if (!string.IsNullOrWhiteSpace(reason)) yield return new CompletedReason(reason);
    }

    private static void ValidateArguments(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidRequest");
        }
        catch (JsonException) { throw I18nCatalog.Error("provider.invalidRequest"); }
    }

    private static JsonElement Get(JsonElement value, string property)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var child) ? child : default;

    public void Dispose()
    {
        if (ownsClient) client.Dispose();
    }
}
