using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Providers;

public sealed class AnthropicMessagesProvider : IModelProvider, IDisposable
{
    private readonly HttpClient client;
    private readonly bool ownsClient;
    public AnthropicMessagesProvider(HttpClient? httpClient = null)
    {
        ownsClient = httpClient is null;
        client = httpClient ?? HardenedHttpClientFactory.Create();
    }
    public ProviderKind Kind => ProviderKind.Anthropic;

    public async Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default)
    {
        var models = new List<ModelDescriptor>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            using var request = ProviderHttp.Request(config, Kind, HttpMethod.Get, "models", apiKey, defaultPrefix: "v1",
                query: cursor is null ? null : "after_id=" + Uri.EscapeDataString(cursor));
            using var response = await ProviderHttp.SendAsync(client, request, cancellationToken).ConfigureAwait(false);
            using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            if (Get(root, "data").ValueKind != JsonValueKind.Array || ProviderHttp.String(root, "type") == "error")
                throw I18nCatalog.Error("provider.invalidResponse");
            foreach (var model in ProviderHttp.Array(root, "data"))
            {
                var id = ProviderHttp.String(model, "id");
                if (string.IsNullOrWhiteSpace(id)) throw I18nCatalog.Error("provider.invalidResponse");
                models.Add(new(id, ProviderHttp.String(model, "display_name") ?? id, true, Kind));
            }
            if (Get(root, "has_more").ValueKind != JsonValueKind.True) break;
            cursor = ProviderHttp.String(root, "last_id");
            if (string.IsNullOrWhiteSpace(cursor) || !cursors.Add(cursor)) throw I18nCatalog.Error("provider.invalidResponse");
        } while (true);
        return models;
    }

    public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey, ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var message = ProviderHttp.Request(config, Kind, HttpMethod.Post, "messages", apiKey, BuildBody(config, request), "v1");
        using var response = await ProviderHttp.SendAsync(client, message, cancellationToken).ConfigureAwait(false);
        if (!request.Stream)
        {
            using var json = await ProviderHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            var reason = ProviderHttp.String(root, "stop_reason");
            if (string.IsNullOrWhiteSpace(reason) || Get(root, "content").ValueKind != JsonValueKind.Array || ProviderHttp.String(root, "type") == "error")
                throw I18nCatalog.Error("provider.invalidResponse");
            var index = 0;
            foreach (var block in ProviderHttp.Array(root, "content"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReadBlock(block, index++, false) is { } delta) yield return delta;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadUsage(Get(root, "usage"), null) is { } usage) yield return new UsageDelta(usage);
            cancellationToken.ThrowIfCancellationRequested();
            yield return new CompletedReason(reason);
            yield break;
        }

        string? stopReason = null;
        ChatUsage? snapshot = null;
        var toolIndexes = new HashSet<int>();
        var emptyToolInputs = new HashSet<int>();
        await using var stream = await ProviderHttp.OpenStreamAsync(response, cancellationToken).ConfigureAwait(false);
        await foreach (var item in SseStreamReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Event == "error") throw I18nCatalog.Error("provider.invalidResponse");
            using var json = ProviderHttp.Json(item.Data);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidResponse");
            switch (ProviderHttp.String(root, "type") ?? item.Event)
            {
                case "error": throw I18nCatalog.Error("provider.invalidResponse");
                case "message_start":
                    if (ReadUsage(Get(Get(root, "message"), "usage"), snapshot) is { } startUsage)
                    { snapshot = startUsage; yield return new UsageDelta(snapshot); }
                    break;
                case "content_block_start":
                    var index = ReadIndex(root);
                    if (ReadBlock(Get(root, "content_block"), index, true) is { } block)
                    {
                        if (block is ToolCallDelta tool)
                        {
                            toolIndexes.Add(index);
                            if (tool.ArgumentsJsonDelta.Length == 0) emptyToolInputs.Add(index);
                        }
                        yield return block;
                    }
                    break;
                case "content_block_delta":
                    var delta = Get(root, "delta");
                    if (ProviderHttp.String(delta, "type") == "text_delta" && ProviderHttp.String(delta, "text") is { Length: > 0 } text)
                        yield return new TextDelta(text);
                    if (ProviderHttp.String(delta, "type") == "input_json_delta")
                    {
                        var toolIndex = ReadIndex(root);
                        if (!toolIndexes.Contains(toolIndex) || ProviderHttp.String(delta, "partial_json") is not { } arguments)
                            throw I18nCatalog.Error("provider.invalidResponse");
                        if (arguments.Length > 0) emptyToolInputs.Remove(toolIndex);
                        yield return new ToolCallDelta(toolIndex, ArgumentsJsonDelta: arguments);
                    }
                    break;
                case "content_block_stop":
                    var stoppedIndex = ReadIndex(root);
                    if (emptyToolInputs.Remove(stoppedIndex)) yield return new ToolCallDelta(stoppedIndex, ArgumentsJsonDelta: "{}");
                    toolIndexes.Remove(stoppedIndex);
                    break;
                case "message_delta":
                    stopReason = ProviderHttp.String(Get(root, "delta"), "stop_reason") ?? stopReason;
                    if (ReadUsage(Get(root, "usage"), snapshot) is { } nextUsage)
                    { snapshot = nextUsage; yield return new UsageDelta(snapshot); }
                    break;
                case "message_stop":
                    if (string.IsNullOrWhiteSpace(stopReason) || toolIndexes.Count > 0) throw I18nCatalog.Error("provider.incompleteStream");
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return new CompletedReason(stopReason);
                    yield break;
            }
        }
        throw I18nCatalog.Error("provider.incompleteStream");
    }

    private static object BuildBody(ProviderEndpointConfig config, ChatCompletionRequest request)
    {
        if (request is null || request.Messages is null || request.Messages.Count == 0 ||
            request.MaxOutputTokens <= 0 || string.IsNullOrWhiteSpace(config.ModelId))
            throw I18nCatalog.Error("provider.invalidRequest");
        var system = new List<string>();
        if (!string.IsNullOrEmpty(request.SystemPrompt)) system.Add(request.SystemPrompt);
        var messages = new List<object>();
        foreach (var message in request.Messages)
        {
            if (message?.Content is null) throw I18nCatalog.Error("provider.invalidRequest");
            if (message.Role == ChatRole.System)
            {
                foreach (var part in message.Content)
                    if (part is TextPart text) system.Add(text.Text); else throw I18nCatalog.Error("provider.invalidRequest");
                continue;
            }
            var role = message.Role switch { ChatRole.User or ChatRole.Tool => "user", ChatRole.Assistant => "assistant", _ => throw I18nCatalog.Error("provider.invalidRequest") };
            var content = new List<object>();
            foreach (var part in message.Content)
            {
                content.Add(part switch
                {
                    TextPart text when message.Role != ChatRole.Tool => new { type = "text", text = text.Text },
                    ImageDataPart image when message.Role == ChatRole.User => new { type = "image", source = new { type = "base64", media_type = image.MediaType, data = image.Base64Data } },
                    ToolUsePart tool when message.Role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(tool.Id) && !string.IsNullOrWhiteSpace(tool.Name)
                        => new { type = "tool_use", id = tool.Id, name = tool.Name, input = ReadArguments(tool.ArgumentsJson) },
                    ToolResultPart result when message.Role is ChatRole.Tool or ChatRole.User && !string.IsNullOrWhiteSpace(result.ToolCallId)
                        => new { type = "tool_result", tool_use_id = result.ToolCallId, content = result.Content, is_error = result.IsError },
                    _ => throw I18nCatalog.Error("provider.invalidRequest")
                });
            }
            messages.Add(new { role, content });
        }
        var body = new Dictionary<string, object> { ["model"] = config.ModelId, ["messages"] = messages, ["max_tokens"] = request.MaxOutputTokens, ["stream"] = request.Stream };
        if (system.Count > 0)
        {
            var block = new Dictionary<string, object> { ["type"] = "text", ["text"] = string.Join("\n\n", system) };
            if (request.EnablePromptCaching) block["cache_control"] = new { type = "ephemeral" };
            body["system"] = new[] { block };
        }
        if (request.Tools is { Count: > 0 })
        {
            var tools = request.Tools.Select(tool =>
            {
                if (string.IsNullOrWhiteSpace(tool.Name) || tool.Parameters.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidRequest");
                return new Dictionary<string, object> { ["name"] = tool.Name, ["description"] = tool.Description, ["input_schema"] = tool.Parameters };
            }).ToArray();
            // A breakpoint on the final definition caches the full tool prefix without exhausting the four-breakpoint limit.
            if (request.EnablePromptCaching) tools[^1]["cache_control"] = new { type = "ephemeral" };
            body["tools"] = tools;
        }
        return body;
    }

    private static ChatStreamDelta? ReadBlock(JsonElement block, int index, bool streaming)
    {
        if (ProviderHttp.String(block, "type") == "text" && ProviderHttp.String(block, "text") is { Length: > 0 } text) return new TextDelta(text);
        if (ProviderHttp.String(block, "type") != "tool_use") return null;
        var id = ProviderHttp.String(block, "id");
        var name = ProviderHttp.String(block, "name");
        var input = Get(block, "input");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || input.ValueKind != JsonValueKind.Object)
            throw I18nCatalog.Error("provider.invalidResponse");
        return new ToolCallDelta(index, id, name, streaming && !input.EnumerateObject().Any() ? "" : input.GetRawText());
    }

    private static ChatUsage? ReadUsage(JsonElement usage, ChatUsage? previous)
    {
        var input = ProviderHttp.Count(usage, "input_tokens");
        var output = ProviderHttp.Count(usage, "output_tokens");
        var cached = ProviderHttp.Count(usage, "cache_read_input_tokens");
        var written = ProviderHttp.Count(usage, "cache_creation_input_tokens");
        if (input is null && output is null && cached is null && written is null) return null;
        return new(input ?? previous?.InputTokens, output ?? previous?.OutputTokens,
            cached ?? previous?.CachedInputTokens, written ?? previous?.CacheWriteTokens);
    }

    private static JsonElement ReadArguments(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw I18nCatalog.Error("provider.invalidRequest");
            return json.RootElement.Clone();
        }
        catch (JsonException) { throw I18nCatalog.Error("provider.invalidRequest"); }
    }

    private static int ReadIndex(JsonElement root)
    {
        var index = ProviderHttp.Count(root, "index");
        return index is not null and <= int.MaxValue ? (int)index : throw I18nCatalog.Error("provider.invalidResponse");
    }

    private static JsonElement Get(JsonElement value, string property)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var child) ? child : default;

    public void Dispose()
    {
        if (ownsClient) client.Dispose();
    }
}
