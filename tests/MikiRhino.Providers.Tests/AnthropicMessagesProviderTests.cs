using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Providers;
using Xunit;

namespace MikiRhino.Providers.Tests;

public sealed class AnthropicMessagesProviderTests
{
    private static readonly ProviderEndpointConfig Config = new(ProviderKind.Anthropic, "https://anthropic.example", "claude-test");
    private static readonly ChatCompletionRequest Request = new([new(ChatRole.User, [new TextPart("hello")])]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SerializesHeadersImagesToolResultsAndOptionalPromptCache(bool caching)
    {
        JsonElement sent = default;
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal("https://anthropic.example/v1/messages", request.RequestUri!.AbsoluteUri);
            Assert.Equal("private-key", Assert.Single(request.Headers.GetValues("x-api-key")));
            Assert.Equal("2023-06-01", Assert.Single(request.Headers.GetValues("anthropic-version")));
            Assert.Null(request.Headers.Authorization);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            sent = body.RootElement.Clone();
            return FakeHttpMessageHandler.Json("""{"type":"message","role":"assistant","content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn"}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var request = new ChatCompletionRequest([
            new(ChatRole.System, [new TextPart("Rules")]),
            new(ChatRole.User, [new TextPart("Inspect"), new ImageDataPart("image/png", "aW1hZ2U=")]),
            new(ChatRole.Assistant, [new ToolUsePart("old", "inspect", "{\"id\":1}")]),
            new(ChatRole.Tool, [new ToolResultPart("old", "failed", true)])
        ], "Basis", [new("inspect", "Inspect geometry", JsonSerializer.SerializeToElement(new { type = "object" }))], caching, 23, false);
        await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", request));
        Assert.Equal(JsonValueKind.Object, sent.ValueKind);
        Assert.Equal("claude-test", sent.GetProperty("model").GetString());
        Assert.Equal(23, sent.GetProperty("max_tokens").GetInt32());
        Assert.False(sent.GetProperty("stream").GetBoolean());
        var system = sent.GetProperty("system");
        Assert.Equal("Basis\n\nRules", Assert.Single(system.EnumerateArray()).GetProperty("text").GetString());
        foreach (var block in system.EnumerateArray()) AssertCache(block, caching);
        var tool = sent.GetProperty("tools")[0];
        AssertCache(tool, caching);
        Assert.Equal("object", tool.GetProperty("input_schema").GetProperty("type").GetString());
        var messages = sent.GetProperty("messages");
        Assert.Equal(3, messages.GetArrayLength());
        var image = messages[0].GetProperty("content")[1].GetProperty("source");
        Assert.Equal("base64", image.GetProperty("type").GetString());
        Assert.Equal("image/png", image.GetProperty("media_type").GetString());
        Assert.Equal("aW1hZ2U=", image.GetProperty("data").GetString());
        Assert.Equal(1, messages[1].GetProperty("content")[0].GetProperty("input").GetProperty("id").GetInt32());
        Assert.Equal("user", messages[2].GetProperty("role").GetString());
        var result = messages[2].GetProperty("content")[0];
        Assert.Equal("old", result.GetProperty("tool_use_id").GetString());
        Assert.Equal("failed", result.GetProperty("content").GetString());
        Assert.True(result.GetProperty("is_error").GetBoolean());
    }

    [Fact]
    public async Task CachesTheEntireToolPrefixWithoutExceedingProviderBreakpointLimit()
    {
        JsonElement sent = default;
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            sent = body.RootElement.Clone();
            return FakeHttpMessageHandler.Json("{\"content\":[],\"stop_reason\":\"end_turn\"}");
        });
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var tools = Enumerable.Range(0, 7).Select(index => new ToolDefinition($"tool_{index}", "Inspect", JsonSerializer.SerializeToElement(new { type = "object" }))).ToArray();
        await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Tools = tools, SystemPrompt = "Rules", EnablePromptCaching = true, Stream = false }));
        Assert.Equal(JsonValueKind.Object, sent.ValueKind);
        var definitions = sent.GetProperty("tools");
        Assert.Equal(7, definitions.GetArrayLength());
        Assert.All(definitions.EnumerateArray().Take(6), definition => AssertCache(definition, false));
        AssertCache(definitions[6], true);
        AssertCache(Assert.Single(sent.GetProperty("system").EnumerateArray()), true);
    }

    [Fact]
    public async Task StreamsIndexedToolFragmentsAndMergesCumulativeUsageSnapshots()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("""
            event: message_start
            data: {"type":"message_start","message":{"id":"msg","type":"message","role":"assistant","content":[],"stop_reason":null,"usage":{"input_tokens":25,"output_tokens":1,"cache_read_input_tokens":8,"cache_creation_input_tokens":2}}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Plán 🧩"}}

            event: ping
            data: {"type":"ping"}

            event: content_block_start
            data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"a","name":"draw","input":{}}}

            event: content_block_start
            data: {"type":"content_block_start","index":3,"content_block":{"type":"tool_use","id":"b","name":"inspect","input":{}}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":3,"delta":{"type":"input_json_delta","partial_json":"{\"id\":"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"r\":2}"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":3,"delta":{"type":"input_json_delta","partial_json":"3}"}}

            event: content_block_stop
            data: {"type":"content_block_stop","index":1}

            event: content_block_stop
            data: {"type":"content_block_stop","index":3}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"max_tokens"},"usage":{"output_tokens":7}}

            event: message_stop
            data: {"type":"message_stop"}

            """, 1));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request));
        Assert.Equal("Plán 🧩", Assert.Single(deltas.OfType<TextDelta>()).Text);
        var calls = deltas.OfType<ToolCallDelta>().ToArray();
        Assert.Equal(new ToolCallDelta(1, "a", "draw"), calls[0]);
        Assert.Equal(new ToolCallDelta(3, "b", "inspect"), calls[1]);
        Assert.Equal("{\"r\":2}", string.Concat(calls.Where(call => call.Index == 1).Select(call => call.ArgumentsJsonDelta)));
        Assert.Equal("{\"id\":3}", string.Concat(calls.Where(call => call.Index == 3).Select(call => call.ArgumentsJsonDelta)));
        Assert.Equal([new ChatUsage(25, 1, 8, 2), new ChatUsage(25, 7, 8, 2)], deltas.OfType<UsageDelta>().Select(delta => delta.Usage));
        Assert.Equal("max_tokens", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
    }

    [Fact]
    public async Task NonStreamingReturnsToolInputAndOnlyObservedUsageFields()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("""{"type":"message","role":"assistant","content":[{"type":"text","text":"partial"},{"type":"tool_use","id":"a","name":"draw","input":{"radius":2}}],"stop_reason":"max_tokens","usage":{"cache_read_input_tokens":0}}"""));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = false }));
        Assert.Equal("partial", Assert.Single(deltas.OfType<TextDelta>()).Text);
        Assert.Equal(new ToolCallDelta(1, "a", "draw", "{\"radius\":2}"), Assert.Single(deltas.OfType<ToolCallDelta>()));
        Assert.Equal(new ChatUsage(CachedInputTokens: 0), Assert.Single(deltas.OfType<UsageDelta>()).Usage);
        Assert.Equal("max_tokens", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingUsageRemainsUnobserved(bool stream)
    {
        using var handler = new FakeHttpMessageHandler(_ => stream
            ? FakeHttpMessageHandler.Sse("data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"}}\n\ndata: {\"type\":\"message_stop\"}\n\n")
            : FakeHttpMessageHandler.Json("{\"content\":[],\"stop_reason\":\"end_turn\"}"));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = stream }));
        Assert.Empty(deltas.OfType<UsageDelta>());
        Assert.Equal("end_turn", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
    }

    [Fact]
    public async Task ListsModelsWithCustomPrefixAndProviderDisplayName()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("https://anthropic.example/proxy/models", request.RequestUri!.AbsoluteUri);
            return FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"claude-a\",\"display_name\":\"Claude A\"}],\"has_more\":false}");
        });
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var models = await provider.ListModelsAsync(new(ProviderKind.Anthropic, "https://anthropic.example/proxy"), "key");
        Assert.Equal(new("claude-a", "Claude A", true, ProviderKind.Anthropic), Assert.Single(models));
    }

    [Fact]
    public async Task FollowsModelPaginationWithoutLosingLaterModels()
    {
        using var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Query switch
        {
            "" => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"a\"}],\"last_id\":\"a\",\"has_more\":true}"),
            "?after_id=a" => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"b\"}],\"has_more\":false}"),
            _ => throw new InvalidOperationException("Unexpected pagination query")
        });
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var models = await provider.ListModelsAsync(Config, "key");
        Assert.Equal(["a", "b"], models.Select(model => model.Id));
    }

    [Fact]
    public async Task PreservesEmptyToolInputWhenNoArgumentFragmentsArrive()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("""
            data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"a","name":"inspect","input":{}}}

            data: {"type":"content_block_stop","index":1}

            data: {"type":"message_delta","delta":{"stop_reason":"tool_use"}}

            data: {"type":"message_stop"}

            """));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request));
        Assert.Equal("{}", string.Concat(deltas.OfType<ToolCallDelta>().Select(delta => delta.ArgumentsJsonDelta)));
    }

    [Theory]
    [InlineData("data: {\"type\":\"message_start\",\"message\":{}}\n\n")]
    [InlineData("data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"}}\n\n")]
    public async Task RequiresMessageStopBeforeReportingCompletion(string wire)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse(wire));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request)));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsMessageStopWithAnUnclosedToolBlock(bool hasArguments)
    {
        var arguments = hasArguments ? "data: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{}\"}}\n\n" : "";
        var wire = "data: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"tool_use\",\"id\":\"a\",\"name\":\"inspect\",\"input\":{}}}\n\n" + arguments +
            "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"tool_use\"}}\n\ndata: {\"type\":\"message_stop\"}\n\n";
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse(wire));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request)));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CancellationStopsBufferedUsageAndCompletion(int deltasBeforeCancellation)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}],\"usage\":{\"input_tokens\":3,\"output_tokens\":1},\"stop_reason\":\"end_turn\"}"));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        using var cancellation = new CancellationTokenSource();
        await using var iterator = provider.StreamCompletionAsync(Config, "key", Request with { Stream = false }, cancellation.Token).GetAsyncEnumerator();
        for (var i = 0; i < deltasBeforeCancellation; i++) Assert.True(await iterator.MoveNextAsync());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => iterator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task InBandErrorDoesNotLeakProviderBody()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"api_error\",\"message\":\"private-key prompt\"}}\n\n"));
        using var client = new HttpClient(handler);
        using var provider = new AnthropicMessagesProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", Request)));
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
        Assert.Null(error.InnerException);
    }

    private static void AssertCache(JsonElement value, bool enabled)
    {
        Assert.Equal(enabled, value.TryGetProperty("cache_control", out var cache));
        if (enabled) Assert.Equal("ephemeral", cache.GetProperty("type").GetString());
    }
}
