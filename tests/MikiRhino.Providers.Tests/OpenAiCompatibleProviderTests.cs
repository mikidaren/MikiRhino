using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Http;
using MikiRhino.Providers.Providers;
using Xunit;

namespace MikiRhino.Providers.Tests;

public sealed class OpenAiCompatibleProviderTests
{
    private static readonly ProviderEndpointConfig Config = new(ProviderKind.OpenAiCompatible, "https://model.example/gateway/openai", "test-model");
    private static readonly ChatCompletionRequest Request = new([new(ChatRole.User, [new TextPart("hello")])]);

    [Fact]
    public async Task MagpieDiscoveryPreservesMetadataAndExcludesExplicitlyUnsupportedTools()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("http://localhost:11434/v1/models", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return FakeHttpMessageHandler.Json("""{"data":[{"id":"local-a","magpie_label":"Local A","group":"Local","tool_call":true},{"id":"text-only","tool_call":false},{"id":"unknown"}]}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new MagpieGatewayPreset(client);
        var models = await provider.ListModelsAsync(new(ProviderKind.MagpieGateway, "http://localhost:11434", allowMissingKeyForLoopback: true), null);
        Assert.Equal(["local-a", "unknown"], models.Select(model => model.Id));
        Assert.Equal(new("local-a", "Local A", true, ProviderKind.MagpieGateway, "Local", "Local A"), models[0]);
        Assert.Null(models[1].SupportsTools);
    }

    [Fact]
    public async Task SerializesHistoryImagesAndToolsAndPreservesInterleavedArgumentFragments()
    {
        JsonElement sent = default;
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal("https://model.example/gateway/openai/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("private-key", request.Headers.Authorization.Parameter);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            sent = body.RootElement.Clone();
            return FakeHttpMessageHandler.Sse("""
                data: {"choices":[{"index":0,"delta":{"content":"模型 "},"finish_reason":null}]}

                data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":1,"id":"b","type":"function","function":{"name":"inspect","arguments":"{\"id\":"}},{"index":0,"id":"a","type":"function","function":{"name":"draw","arguments":"{\"r\":"}}]},"finish_reason":null}]}

                data: {"choices":[{"index":0,"delta":{"content":"ready","tool_calls":[{"index":0,"function":{"arguments":"2}"}},{"index":1,"function":{"arguments":"3}"}}]},"finish_reason":"tool_calls"}]}

                data: {"choices":[],"usage":{"prompt_tokens":11,"completion_tokens":7,"prompt_tokens_details":{"cached_tokens":4}}}

                data: [DONE]

                """, 1);
        });
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var request = new ChatCompletionRequest([
            new(ChatRole.System, [new TextPart("Rules")]),
            new(ChatRole.User, [new TextPart("Inspect"), new ImageDataPart("image/png", "aW1hZ2U=")]),
            new(ChatRole.Assistant, [new TextPart("Checking"), new ToolUsePart("old", "inspect", "{\"id\":1}")]),
            new(ChatRole.Tool, [new ToolResultPart("old", "measured")])
        ], "Basis", [new("inspect", "Inspect geometry", JsonSerializer.SerializeToElement(new { type = "object" }))], MaxOutputTokens: 23);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", request));
        Assert.Equal(JsonValueKind.Object, sent.ValueKind);
        Assert.Equal("test-model", sent.GetProperty("model").GetString());
        Assert.Equal(23, sent.GetProperty("max_tokens").GetInt32());
        Assert.True(sent.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
        var messages = sent.GetProperty("messages");
        Assert.Equal("Basis", messages[0].GetProperty("content").GetString());
        Assert.Equal("Rules", messages[1].GetProperty("content").GetString());
        Assert.Equal("data:image/png;base64,aW1hZ2U=", messages[2].GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("{\"id\":1}", messages[3].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("arguments").GetString());
        Assert.Equal("old", messages[4].GetProperty("tool_call_id").GetString());
        Assert.Equal("measured", messages[4].GetProperty("content").GetString());
        Assert.Equal("object", sent.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters").GetProperty("type").GetString());
        Assert.Equal("模型 ready", string.Concat(deltas.OfType<TextDelta>().Select(delta => delta.Text)));
        var calls = deltas.OfType<ToolCallDelta>().ToArray();
        Assert.Equal("{\"r\":2}", string.Concat(calls.Where(call => call.Index == 0).Select(call => call.ArgumentsJsonDelta)));
        Assert.Equal("{\"id\":3}", string.Concat(calls.Where(call => call.Index == 1).Select(call => call.ArgumentsJsonDelta)));
        Assert.Equal("b", calls[0].Id);
        Assert.Equal("inspect", calls[0].Name);
        Assert.Equal(new ChatUsage(11, 7, 4), Assert.Single(deltas.OfType<UsageDelta>()).Usage);
        Assert.Equal("tool_calls", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("content_filter")]
    public async Task NonStreamingPreservesTruncationAndMissingUsage(string reason)
    {
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.False(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("stream_options", out _));
            return FakeHttpMessageHandler.Json($$$"""{"choices":[{"index":0,"message":{"role":"assistant","content":"partial","tool_calls":[{"id":"a","type":"function","function":{"name":"inspect","arguments":"{}"}}]},"finish_reason":"{{{reason}}}"}]}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = false }));
        Assert.Equal("partial", Assert.Single(deltas.OfType<TextDelta>()).Text);
        Assert.Equal(new ToolCallDelta(0, "a", "inspect", "{}"), Assert.Single(deltas.OfType<ToolCallDelta>()));
        Assert.Equal(reason, Assert.Single(deltas.OfType<CompletedReason>()).Reason);
        Assert.Empty(deltas.OfType<UsageDelta>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("data: [DONE]\n\n")]
    public async Task RejectsAnIncompleteStreamEvenWithDoneSentinel(string tail)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"partial\"}}]}\n\n" + tail));
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request)));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task RequiresDoneSentinelEvenAfterFinishReason()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"partial\"},\"finish_reason\":\"stop\"}]}\n\n"));
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request)));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task CompletedStreamWithNoUsageKeepsUsageUnknown()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"done\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n"));
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request));
        Assert.Equal("stop", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
        Assert.Empty(deltas.OfType<UsageDelta>());
    }

    [Theory]
    [InlineData("data: {\"error\":{\"message\":\"private-key body prompt\"}}\n\n")]
    [InlineData("data: {private-key body prompt\n\n")]
    public async Task InBandOrMalformedErrorsAreLocalizedAndDoNotLeakResponse(string wire)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse(wire));
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", Request)));
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task HttpErrorsAreSanitizedAndCancellationIsPropagated()
    {
        using var handler = new FakeHttpMessageHandler(_ => new(HttpStatusCode.BadRequest) { Content = new StringContent("private-key body prompt") });
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ListModelsAsync(Config, "private-key"));
        Assert.Equal("provider.httpError", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ListModelsAsync(Config, "key", cancellation.Token));
    }

    [Fact]
    public async Task CancelsDuringStreamConsumption()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"a\"}}]}\n\ndata: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"b\"},\"finish_reason\":\"stop\"}]}\n\n"));
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        using var cancellation = new CancellationTokenSource();
        await using var iterator = provider.StreamCompletionAsync(Config, "key", Request, cancellation.Token).GetAsyncEnumerator();
        Assert.True(await iterator.MoveNextAsync());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => iterator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task DisposingProviderPreservesInjectedHttpClient()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("{\"data\":[]}"));
        using var client = new HttpClient(handler);
        var provider = new OpenAiCompatibleProvider(client);
        provider.Dispose();
        using var response = await client.GetAsync("https://model.example");
        Assert.True(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task BodyReadFailuresDoNotLeakOriginalException()
    {
        using var handler = new FakeHttpMessageHandler(_ => new(HttpStatusCode.OK) { Content = new FailingContent() });
        using var client = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ListModelsAsync(Config, "private-key"));
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void DefaultHttpHandlerDisablesRedirectsProxiesAndCookies()
    {
        using var handler = HardenedHttpClientFactory.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
    }

    [Fact]
    public async Task SseReaderHandlesBomCommentsMultilineAndFragmentedUtf8()
    {
        using var response = FakeHttpMessageHandler.Sse("\uFEFF: hello\r\nevent: token\r\ndata: 模型\r\ndata: 🧩\r\n\r\n: keepalive\n\nevent: final\ndata: done\n\n", 1);
        await using var stream = await response.Content.ReadAsStreamAsync();
        var events = new List<SseEvent>();
        await foreach (var item in SseStreamReader.ReadAsync(stream)) events.Add(item);
        Assert.Collection(events, item => Assert.Equal(new("token", "模型\n🧩"), item), item => Assert.Equal(new("final", "done"), item));
    }

    [Fact]
    public async Task OversizedCommentLineIsRejectedBeforeEntireLineIsBuffered()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(":" + new string('x', 9 * 1024 * 1024)));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in SseStreamReader.ReadAsync(stream)) { }
        });
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
        Assert.True(stream.Position < stream.Length);
    }

    [Fact]
    public async Task Utf8BomDoesNotDisableMalformedByteRejection()
    {
        await using var stream = new MemoryStream([0xEF, 0xBB, 0xBF, 0xFF, 0x0A, 0x0A]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in SseStreamReader.ReadAsync(stream)) { }
        });
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
    }

    private sealed class FailingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => Task.FromException(new HttpRequestException("private-key body"));
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }
}
