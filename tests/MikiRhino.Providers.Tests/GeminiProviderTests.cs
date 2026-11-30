using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Providers;

namespace MikiRhino.Providers.Tests;

public sealed class GeminiProviderTests
{
    private static readonly ProviderEndpointConfig Config = new(ProviderKind.Gemini, "https://gemini.example/custom", "models/gemini-test");
    private static readonly ChatCompletionRequest Request = new([new(ChatRole.User, [new TextPart("hello")])]);
    private const string Completed = """{"candidates":[{"content":{"role":"model","parts":[{"text":"done"}]},"finishReason":"STOP"}]}""";

    [Theory]
    [InlineData("https://gemini.example", "/v1beta/models")]
    [InlineData("https://gemini.example/v1beta/", "/v1beta/models")]
    [InlineData("https://gemini.example/custom/", "/custom/models")]
    public async Task ListsOnlyGenerateContentModelsWithoutChangingExplicitPrefixes(string endpoint, string path)
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal(path, request.RequestUri!.AbsolutePath);
            Assert.Equal("", request.RequestUri.Query);
            Assert.Equal("private-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
            Assert.Null(request.Headers.Authorization);
            return FakeHttpMessageHandler.Json("""{"models":[{"name":"models/gemini-test","displayName":"Gemini Test","supportedGenerationMethods":["generateContent","countTokens"]},{"name":"models/embed","supportedGenerationMethods":["embedContent"]},{"name":"models/unknown"}]}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var models = await provider.ListModelsAsync(new(ProviderKind.Gemini, endpoint), "private-key");
        Assert.Equal(new("models/gemini-test", "Gemini Test", null, ProviderKind.Gemini), Assert.Single(models));
    }

    [Fact]
    public async Task DiscoveryDoesNotInferToolSupportForImageGenerationModels()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("""{"models":[{"name":"models/gemini-2.5-flash-image","displayName":"Gemini 2.5 Flash Image","supportedGenerationMethods":["generateContent","countTokens"]}]}"""));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var model = Assert.Single(await provider.ListModelsAsync(Config, "key"));
        Assert.Equal("models/gemini-2.5-flash-image", model.Id);
        Assert.Null(model.SupportsTools);
    }

    [Fact]
    public async Task FollowsModelPagesUsingAnEscapedPageToken()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Query.Length == 0) return FakeHttpMessageHandler.Json("""{"models":[],"nextPageToken":"page+2&safe"}""");
            Assert.Equal("?pageToken=page%2B2%26safe", request.RequestUri.Query);
            return FakeHttpMessageHandler.Json("""{"models":[{"name":"models/second","supportedGenerationMethods":["generateContent"]}]}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        Assert.Equal("models/second", Assert.Single(await provider.ListModelsAsync(Config, "key")).Id);
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SerializesSystemImagesFunctionsAndNamedToolResponses(bool isError)
    {
        JsonElement sent = default;
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal("https://gemini.example/custom/models/gemini-test:generateContent", request.RequestUri!.AbsoluteUri);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            sent = json.RootElement.Clone();
            return FakeHttpMessageHandler.Json(Completed);
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var request = new ChatCompletionRequest([
            new(ChatRole.System, [new TextPart("Rules")]),
            new(ChatRole.User, [new TextPart("Inspect"), new ImageDataPart("image/png", "aW1hZ2U=")]),
            new(ChatRole.Assistant, [new ToolUsePart("old", "inspect", "{\"id\":1}")]),
            new(ChatRole.Tool, [new ToolResultPart("old", "measured", isError)])
        ], "Basis", [new("inspect", "Inspect geometry", JsonSerializer.SerializeToElement(new { type = "object" }))], MaxOutputTokens: 23, Stream: false);
        await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", request));
        Assert.Equal(["Basis", "Rules"], sent.GetProperty("systemInstruction").GetProperty("parts").EnumerateArray().Select(part => part.GetProperty("text").GetString()));
        Assert.Equal(23, sent.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32());
        Assert.False(sent.TryGetProperty("stream", out _));
        var contents = sent.GetProperty("contents");
        Assert.Equal(["user", "model", "user"], contents.EnumerateArray().Select(content => content.GetProperty("role").GetString()));
        var image = contents[0].GetProperty("parts")[1].GetProperty("inlineData");
        Assert.Equal("image/png", image.GetProperty("mimeType").GetString());
        Assert.Equal("aW1hZ2U=", image.GetProperty("data").GetString());
        Assert.Equal(1, contents[1].GetProperty("parts")[0].GetProperty("functionCall").GetProperty("args").GetProperty("id").GetInt32());
        var result = contents[2].GetProperty("parts")[0].GetProperty("functionResponse");
        Assert.Equal("inspect", result.GetProperty("name").GetString());
        Assert.Equal("old", result.GetProperty("id").GetString());
        Assert.Equal("measured", result.GetProperty("response").GetProperty(isError ? "error" : "result").GetString());
        var tool = sent.GetProperty("tools")[0].GetProperty("functionDeclarations")[0];
        Assert.Equal("inspect", tool.GetProperty("name").GetString());
        Assert.Equal("object", tool.GetProperty("parameters").GetProperty("type").GetString());
        Assert.DoesNotContain("private-key", sent.GetRawText());
    }

    [Fact]
    public async Task StreamsFragmentedTextDistinctToolCallsAndObservedCacheUsage()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("https://gemini.example/custom/models/gemini-test:streamGenerateContent?alt=sse", request.RequestUri!.AbsoluteUri);
            return FakeHttpMessageHandler.Sse("""
                data: {"candidates":[{"content":{"role":"model","parts":[{"text":"模型 🧩"}]}}]}

                data: {"candidates":[{"content":{"parts":[{"functionCall":{"id":"server-call","name":"inspect","args":{"id":1}}}]}}]}

                data: {"candidates":[{"content":{"parts":[{"functionCall":{"name":"inspect","args":{"id":2}}},{"functionCall":{"name":"draw","args":{"r":3}}}]},"finishReason":"MAX_TOKENS"}],"usageMetadata":{"promptTokenCount":20,"candidatesTokenCount":4,"cachedContentTokenCount":8}}

                """, 1);
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request));
        Assert.Equal("模型 🧩", Assert.Single(deltas.OfType<TextDelta>()).Text);
        Assert.Equal([new ToolCallDelta(0, "server-call", "inspect", "{\"id\":1}"), new(1, "gemini-1", "inspect", "{\"id\":2}"), new(2, "gemini-2", "draw", "{\"r\":3}")], deltas.OfType<ToolCallDelta>());
        Assert.Equal(new ChatUsage(20, 4, 8), Assert.Single(deltas.OfType<UsageDelta>()).Usage);
        Assert.Equal("MAX_TOKENS", Assert.Single(deltas.OfType<CompletedReason>()).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToolRoundTripPreservesEachOpaqueThoughtSignatureAtPartLevel(bool stream)
    {
        const string response = """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"a","name":"inspect","args":{"id":1}},"thoughtSignature":"AQID+/==opaque-a"},{"functionCall":{"id":"b","name":"draw","args":{"r":2}},"thoughtSignature":"BAUG/+=opaque-b"},{"functionCall":{"id":"c","name":"measure","args":{}}}]},"finishReason":"STOP"}]}""";
        JsonElement replay = default;
        var sent = 0;
        using var handler = new FakeHttpMessageHandler(async (message, cancellationToken) =>
        {
            if (++sent == 1) return stream ? FakeHttpMessageHandler.Sse("data: " + response + "\n\n", 1) : FakeHttpMessageHandler.Json(response);
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
            replay = body.RootElement.Clone();
            return FakeHttpMessageHandler.Json(Completed);
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = stream }));
        var calls = deltas.OfType<ToolCallDelta>().ToArray();
        Assert.Equal(["AQID+/==opaque-a", "BAUG/+=opaque-b", null], calls.Select(call => call.ThoughtSignature));
        var history = new ChatCompletionRequest([
            .. Request.Messages,
            new(ChatRole.Assistant, calls.Select(call => new ToolUsePart(call.Id!, call.Name!, call.ArgumentsJsonDelta, call.ThoughtSignature)).ToArray()),
            new(ChatRole.Tool, calls.Select(call => new ToolResultPart(call.Id!, "done")).ToArray())
        ], Stream: false);
        await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", history));
        var parts = replay.GetProperty("contents")[1].GetProperty("parts");
        Assert.Equal("AQID+/==opaque-a", parts[0].GetProperty("thoughtSignature").GetString());
        Assert.Equal("BAUG/+=opaque-b", parts[1].GetProperty("thoughtSignature").GetString());
        Assert.False(parts[2].TryGetProperty("thoughtSignature", out _));
        foreach (var part in parts.EnumerateArray()) Assert.False(part.GetProperty("functionCall").TryGetProperty("thoughtSignature", out _));
        Assert.Equal(["inspect", "draw", "measure"], replay.GetProperty("contents")[2].GetProperty("parts").EnumerateArray().Select(part => part.GetProperty("functionResponse").GetProperty("name").GetString()));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("MAX_TOKENS")]
    [InlineData("SAFETY")]
    public async Task NonStreamingPreservesFinishReasonsAndUnknownUsageFields(string reason)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json($$$"""{"candidates":[{"content":{"parts":[{"text":"partial"}]},"finishReason":"{{{reason}}}"}],"usageMetadata":{"candidatesTokenCount":4}}"""));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = false }));
        Assert.Equal(reason, Assert.Single(deltas.OfType<CompletedReason>()).Reason);
        Assert.Equal(new ChatUsage(OutputTokens: 4), Assert.Single(deltas.OfType<UsageDelta>()).Usage);
    }

    [Fact]
    public async Task MissingUsageIsNotEstimatedAndPromptBlocksAreCompleted()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("""{"promptFeedback":{"blockReason":"SAFETY"}}"""));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var deltas = await FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = false }));
        Assert.Equal(new CompletedReason("SAFETY"), Assert.Single(deltas));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsResponsesThatEndWithoutAFinishReason(bool stream)
    {
        const string partial = """{"candidates":[{"content":{"parts":[{"text":"partial"}]}}]}""";
        using var handler = new FakeHttpMessageHandler(_ => stream ? FakeHttpMessageHandler.Sse("data: " + partial + "\n\n") : FakeHttpMessageHandler.Json(partial));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = stream })));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task UnspecifiedReasonsDoNotMarkAnIncompleteResponseComplete(bool stream, bool prompt)
    {
        var body = prompt ? """{"promptFeedback":{"blockReason":"BLOCK_REASON_UNSPECIFIED"}}""" : """{"candidates":[{"finishReason":"FINISH_REASON_UNSPECIFIED"}]}""";
        using var handler = new FakeHttpMessageHandler(_ => stream ? FakeHttpMessageHandler.Sse("data: " + body + "\n\n") : FakeHttpMessageHandler.Json(body));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", Request with { Stream = stream })));
        Assert.Equal("provider.incompleteStream", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"private-key prompt\"}}")]
    [InlineData("{private-key prompt")]
    [InlineData("[]")]
    public async Task MalformedAndInBandErrorsDoNotExposeResponseContent(string body)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: " + body + "\n\n"));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "private-key", Request)));
        Assert.Equal("provider.invalidResponse", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task HttpFailuresAreSanitized()
    {
        using var handler = new FakeHttpMessageHandler(_ => new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("private-key prompt") });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ListModelsAsync(Config, "private-key"));
        Assert.Equal("provider.httpError", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-key", error.ToString());
    }

    [Fact]
    public async Task CancellationPreventsSendingAndInterruptsStreamConsumption()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Sse("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"first\"}]}}]}\n\ndata: " + Completed + "\n\n", 1));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ListModelsAsync(Config, "key", cancellation.Token));
        Assert.Equal(0, handler.Calls);
        using var during = new CancellationTokenSource();
        await using var iterator = provider.StreamCompletionAsync(Config, "key", Request, during.Token).GetAsyncEnumerator();
        Assert.True(await iterator.MoveNextAsync());
        during.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => iterator.MoveNextAsync().AsTask());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidToolHistoryIsRejectedBeforeSending(bool orphan)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json(Completed));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        ChatContentPart part = orphan ? new ToolResultPart("unknown", "result") : new ToolUsePart("id", "inspect", "{private-key");
        var request = new ChatCompletionRequest([new(orphan ? ChatRole.Tool : ChatRole.Assistant, [part])]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(provider.StreamCompletionAsync(Config, "key", request)));
        Assert.Equal("provider.invalidRequest", error.Data["i18nKey"]);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task DisposalPreservesAnInjectedClient()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("{}"));
        using var client = new HttpClient(handler);
        var provider = new GeminiProvider(client);
        provider.Dispose();
        using var response = await client.GetAsync("https://gemini.example");
        Assert.True(response.IsSuccessStatusCode);
    }
}
