using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MikiRhino.Benchmarks.Tests;

public sealed class LiveBenchmarkCliTests
{
    private const string Secret = "byok-secret-canary-72eb04";
    private const string Reply = "private-model-response-canary";

    [Theory]
    [InlineData("OpenAiCompatible", "", "/v1/chat/completions")]
    [InlineData("OpenAiCompatible", "tenant/custom/", "/tenant/custom/chat/completions")]
    [InlineData("MagpieGateway", "", "/v1/chat/completions")]
    [InlineData("Anthropic", "", "/v1/messages")]
    [InlineData("Gemini", "", "/v1beta/models/local-test-model:streamGenerateContent?alt=sse")]
    public async Task LiveCliUsesHttpToolReadbackAndObservedUsageWithoutPersistingPrivateContent(string provider, string prefix, string path)
    {
        await using var server = new MockServer((request, turn) => turn == 1
            ? ProviderSse(provider, "sync_compute_wwr", "{\"maxWwrThreshold\":0.45}", usage: true)
            : ProviderSse(provider, text: Reply));
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url + prefix, provider));
        Assert.Equal(0, run.Code);
        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, request =>
        {
            Assert.Equal(path, request.Path);
            Assert.True(provider switch
            {
                "Anthropic" => request.AnthropicKey == Secret,
                "Gemini" => request.GeminiKey == Secret,
                _ => request.Authorization == "Bearer " + Secret
            });
            Assert.False(request.Body.Contains(Secret, StringComparison.Ordinal));
        });
        Assert.Contains("ViolatingObjectIds", server.Requests[1].Body);
        using var card = ReadCard(output.Path);
        var root = card.RootElement;
        Assert.Equal("live-byok", root.GetProperty("mode").GetString());
        Assert.Equal(provider, root.GetProperty("providerKind").GetString());
        Assert.Equal("local-test-model", root.GetProperty("modelId").GetString());
        Assert.Equal(1, root.GetProperty("passed").GetInt32());
        Assert.Equal(1, root.GetProperty("totalCases").GetInt32());
        Assert.Equal(13, root.GetProperty("inputTokens").GetInt64());
        Assert.Equal(5, root.GetProperty("outputTokens").GetInt64());
        Assert.Equal(3, root.GetProperty("cachedInputTokens").GetInt64());
        Assert.Equal(1, root.GetProperty("callsWithUsage").GetInt64());
        Assert.Equal(1, root.GetProperty("callsWithoutUsage").GetInt64());
        Assert.True(root.GetProperty("wallTimeMs").GetInt64() >= 0);
        Assert.False(root.GetProperty("nativeGeometryVerified").GetBoolean());
        Assert.Equal(12, root.GetProperty("maxModelCallsPerCase").GetInt32());
        var row = Assert.Single(root.GetProperty("cases").EnumerateArray());
        Assert.Equal("sync-wwr-audit", row.GetProperty("id").GetString());
        Assert.True(row.GetProperty("passed").GetBoolean());
        Assert.Equal(1, row.GetProperty("metrics").GetProperty("toolDispatches").GetInt32());
        var markdown = File.ReadAllText(System.IO.Path.Combine(output.Path, "scorecard.md"));
        Assert.Contains("live-byok", markdown);
        Assert.Contains(provider, markdown);
        Assert.Contains("local-test-model", markdown);
        Assert.Contains("deterministic", markdown);
        Assert.DoesNotContain("fixed provider fixtures", markdown);
        AssertPrivate(output.Path, run, Secret, Reply, "maxWwrThreshold", "Flag facades", "Authorization");
    }

    [Theory]
    [InlineData("OpenAiCompatible")]
    [InlineData("MagpieGateway")]
    [InlineData("Anthropic")]
    [InlineData("Gemini")]
    public async Task CredentialReflectedAfterVerifiedToolReadbackFailsTheBenchmarkWithoutLeaking(string provider)
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? ProviderSse(provider, "sync_compute_wwr", "{\"maxWwrThreshold\":0.45}", usage: true)
            : ProviderSse(provider, text: Reply + Secret));
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url, provider));
        Assert.Equal(1, run.Code);
        Assert.Equal(2, server.Requests.Count);
        Assert.Contains("ViolatingObjectIds", server.Requests[1].Body);
        Assert.All(server.Requests, request => Assert.DoesNotContain(Secret, request.Body));
        using var card = ReadCard(output.Path);
        Assert.Equal(0, card.RootElement.GetProperty("passed").GetInt32());
        Assert.Equal(1, card.RootElement.GetProperty("totalCases").GetInt32());
        var row = Assert.Single(card.RootElement.GetProperty("cases").EnumerateArray());
        Assert.Equal("sync-wwr-audit", row.GetProperty("id").GetString());
        Assert.False(row.GetProperty("passed").GetBoolean());
        var metrics = row.GetProperty("metrics");
        Assert.Equal("failed", metrics.GetProperty("outcome").GetString());
        Assert.Equal(2, metrics.GetProperty("modelCalls").GetInt32());
        Assert.Equal(1, metrics.GetProperty("toolDispatches").GetInt32());
        Assert.Equal(13, card.RootElement.GetProperty("inputTokens").GetInt64());
        Assert.Equal(5, card.RootElement.GetProperty("outputTokens").GetInt64());
        Assert.Equal(3, card.RootElement.GetProperty("cachedInputTokens").GetInt64());
        Assert.Equal(1, card.RootElement.GetProperty("callsWithUsage").GetInt64());
        Assert.Equal(1, card.RootElement.GetProperty("callsWithoutUsage").GetInt64());
        Assert.Contains("| sync-wwr-audit | FAIL |", File.ReadAllText(System.IO.Path.Combine(output.Path, "scorecard.md")));
        AssertPrivate(output.Path, run, Secret, Reply, server.Url, "maxWwrThreshold", "Flag facades", "Authorization");
    }

    [Fact]
    public async Task AllSixLiveCasesReachTheFrozenVerifiersThroughSequentialHttpToolCalls()
    {
        var turns = new Dictionary<string, int>();
        await using var server = new MockServer((request, _) => FrozenResponse(request, turns));
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url)[..^2]);
        Assert.Equal(0, run.Code);
        using var card = ReadCard(output.Path);
        var root = card.RootElement;
        Assert.Equal(6, root.GetProperty("passed").GetInt32());
        Assert.Equal(6, root.GetProperty("totalCases").GetInt32());
        Assert.Equal(351, root.GetProperty("inputTokens").GetInt64());
        Assert.Equal(135, root.GetProperty("outputTokens").GetInt64());
        Assert.Equal(81, root.GetProperty("cachedInputTokens").GetInt64());
        Assert.Equal(27, root.GetProperty("callsWithUsage").GetInt64());
        Assert.Equal(0, root.GetProperty("callsWithoutUsage").GetInt64());
        var cases = root.GetProperty("cases").EnumerateArray().ToArray();
        Assert.Equal(new[] { "openbim-feasible-3storey", "openbim-infeasible-program", "scale-basis-gate-under-yolo",
            "sync-wwr-audit", "drawing-a1-sheet-plan", "grasshopper-bounds-guard" }, cases.Select(row => row.GetProperty("id").GetString()));
        Assert.All(cases, row => Assert.True(row.GetProperty("passed").GetBoolean()));
        Assert.Equal(new[] { 7, 2, 1, 2, 3, 12 }, cases.Select(row => row.GetProperty("metrics").GetProperty("modelCalls").GetInt32()));
        Assert.Equal(new[] { 6, 1, 1, 1, 2, 1 }, cases.Select(row => row.GetProperty("metrics").GetProperty("toolDispatches").GetInt32()));
        Assert.Equal("declined", cases[2].GetProperty("metrics").GetProperty("outcome").GetString());
        Assert.Equal("limitReached", cases[5].GetProperty("metrics").GetProperty("outcome").GetString());
        Assert.Equal(11, cases[5].GetProperty("metrics").GetProperty("repairReminders").GetInt32());
        Assert.Equal(27, server.Requests.Count);
        AssertPrivate(output.Path, run, Secret, Reply, "Landing", "maxWwrThreshold", "bayWidth", "set_design_basis", "room-2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreportedUsageStaysNullAndLoopbackMayRunWithoutAKey(bool missingKey)
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse());
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url), missingKey ? null : Secret);
        Assert.Equal(0, run.Code);
        using var card = ReadCard(output.Path);
        foreach (var name in new[] { "inputTokens", "outputTokens", "cachedInputTokens" })
            Assert.Equal(JsonValueKind.Null, card.RootElement.GetProperty(name).ValueKind);
        Assert.Equal(0, card.RootElement.GetProperty("callsWithUsage").GetInt64());
        Assert.Equal(2, card.RootElement.GetProperty("callsWithoutUsage").GetInt64());
        Assert.Contains("unknown", File.ReadAllText(System.IO.Path.Combine(output.Path, "scorecard.md")));
        if (missingKey) Assert.All(server.Requests, request => Assert.Null(request.Authorization));
        AssertPrivate(output.Path, run, Secret, Reply);
    }

    [Fact]
    public async Task RemoteEndpointRequiresTheNamedEnvironmentKeyBeforeMakingAnyRequest()
    {
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs("https://example.invalid/"), secret: null);
        Assert.Equal(2, run.Code);
        Assert.Contains("environment variable", run.Stderr);
        Assert.Contains("require a key", run.Stderr);
        Assert.Empty(Directory.GetFiles(output.Path));
        AssertPrivate(output.Path, run, Secret, "example.invalid");
    }

    [Theory]
    [InlineData("unknown-option")]
    [InlineData("conflicting-mode")]
    [InlineData("duplicate")]
    [InlineData("missing-value")]
    [InlineData("provider")]
    [InlineData("numeric-provider")]
    [InlineData("case")]
    [InlineData("raw-key")]
    [InlineData("model-control")]
    [InlineData("url-userinfo")]
    [InlineData("url-query")]
    [InlineData("url-fragment")]
    [InlineData("remote-http")]
    public async Task InvalidArgumentsAndUnsafeEndpointsFailClosedWithoutEchoOrNetwork(string variant)
    {
        await using var server = new MockServer((_, _) => Sse());
        using var output = new OutputDirectory();
        var args = LiveArgs(server.Url).ToList();
        void Set(string option, string value) => args[args.IndexOf(option) + 1] = value;
        switch (variant)
        {
            case "unknown-option": args.Add("--" + Secret); break;
            case "conflicting-mode": args.Add("--offline"); break;
            case "duplicate": args.AddRange(["--model", Secret]); break;
            case "missing-value": args.RemoveAt(args.IndexOf("--model") + 1); break;
            case "provider": Set("--provider", Secret); break;
            case "numeric-provider": Set("--provider", "0"); break;
            case "case": Set("--case", Secret); break;
            case "raw-key": args.AddRange(["--api-key", Secret]); break;
            case "model-control": Set("--model", Secret + "\n"); break;
            case "url-userinfo": Set("--base-url", server.Url.Replace("http://", "http://" + Secret + "@")); break;
            case "url-query": Set("--base-url", server.Url + "?token=" + Secret); break;
            case "url-fragment": Set("--base-url", server.Url + "#" + Secret); break;
            case "remote-http": Set("--base-url", "http://example.invalid/" + Secret); break;
        }
        var run = await RunCli(output.Path, args.ToArray());
        Assert.Equal(2, run.Code);
        Assert.NotEmpty(run.Stderr);
        Assert.Empty(server.Requests);
        Assert.Empty(Directory.GetFiles(output.Path));
        AssertPrivate(output.Path, run, Secret, server.Url, "example.invalid");
    }

    [Theory]
    [InlineData("http-error")]
    [InlineData("invalid-json")]
    [InlineData("incomplete-stream")]
    [InlineData("invalid-tool-arguments")]
    [InlineData("text-without-tools")]
    [InlineData("partial-usage")]
    [InlineData("redirect")]
    public async Task FailedProviderOrUnverifiedAnswerCannotPassOrLeakResponseContent(string variant)
    {
        await using var destination = new MockServer((_, _) => Sse());
        await using var server = new MockServer((_, _) => variant switch
        {
            "http-error" => new(Secret + Reply, 401),
            "invalid-json" => new("data: " + Secret + Reply + "{bad-json\n\n"),
            "incomplete-stream" or "partial-usage" => new(Sse(text: Secret + Reply, usage: variant == "partial-usage").Body.Replace("data: [DONE]\n\n", "")),
            "invalid-tool-arguments" => Sse("sync_compute_wwr", "{" + Secret + Reply),
            "redirect" => new(Secret + Reply, 302, destination.Url + Secret),
            "text-without-tools" => Sse(text: Reply),
            _ => Sse(text: Secret + Reply)
        });
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url));
        Assert.Equal(1, run.Code);
        Assert.Single(server.Requests);
        Assert.Empty(destination.Requests);
        using var card = ReadCard(output.Path);
        Assert.Equal(0, card.RootElement.GetProperty("passed").GetInt32());
        var row = Assert.Single(card.RootElement.GetProperty("cases").EnumerateArray());
        Assert.False(row.GetProperty("passed").GetBoolean());
        Assert.Equal(variant == "text-without-tools" ? "completed" : "failed", row.GetProperty("metrics").GetProperty("outcome").GetString());
        Assert.Equal(variant == "partial-usage" ? 1 : 0, card.RootElement.GetProperty("callsWithUsage").GetInt32());
        if (variant == "partial-usage") Assert.Equal(13, card.RootElement.GetProperty("inputTokens").GetInt32());
        else Assert.Equal(JsonValueKind.Null, card.RootElement.GetProperty("inputTokens").ValueKind);
        AssertPrivate(output.Path, run, Secret, Reply, server.Url, destination.Url, "Flag facades", "maxWwrThreshold");
    }

    [Theory]
    [InlineData("credential")]
    [InlineData("embedded-credential")]
    [InlineData("markdown")]
    public async Task ModelMetadataAndOutputPathsCannotEchoCredentialsOrMarkup(string variant)
    {
        var model = variant switch { "credential" => Secret, "embedded-credential" => "prefix-" + Secret, _ => "model|![" + Reply + "](https://example.invalid)" };
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse(text: Reply));
        using var output = new OutputDirectory();
        var directory = System.IO.Path.Combine(output.Path, Secret);
        var run = await RunCli(directory, LiveArgs(server.Url, model: model));
        Assert.Equal(0, run.Code);
        using var card = ReadCard(directory);
        Assert.Equal("[redacted]", card.RootElement.GetProperty("modelId").GetString());
        AssertPrivate(output.Path, run, Secret, Reply);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UrlShapedModelMetadataCannotPersistAnEndpoint(bool protocolRelative)
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse());
        using var output = new OutputDirectory();
        var endpoint = server.Url + "private-tenant-canary";
        var model = protocolRelative ? endpoint["http:".Length..] : endpoint;
        var run = await RunCli(output.Path, LiveArgs(endpoint, model: model));
        Assert.Equal(0, run.Code);
        Assert.Equal(2, server.Requests.Count);
        using var card = ReadCard(output.Path);
        Assert.Equal("[redacted]", card.RootElement.GetProperty("modelId").GetString());
        AssertPrivate(output.Path, run, model, "private-tenant-canary", Secret, Reply);
    }

    [Theory]
    [InlineData("organization/model-id")]
    [InlineData("model:8b")]
    public async Task ProviderModelPathsAndTagsRemainVisibleInScorecards(string model)
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse());
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url, model: model));
        Assert.Equal(0, run.Code);
        using var card = ReadCard(output.Path);
        Assert.Equal(model, card.RootElement.GetProperty("modelId").GetString());
        Assert.Contains(model, File.ReadAllText(System.IO.Path.Combine(output.Path, "scorecard.md")));
        AssertPrivate(output.Path, run, Secret, Reply);
    }

    [Fact]
    public async Task CanonicalProviderMetadataIsRedactedWhenItMatchesTheCredential()
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse());
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, LiveArgs(server.Url), secret: "OpenAiCompatible");
        Assert.Equal(0, run.Code);
        using var card = ReadCard(output.Path);
        Assert.Equal("[redacted]", card.RootElement.GetProperty("providerKind").GetString());
        AssertPrivate(output.Path, run, "OpenAiCompatible", Reply);
    }

    [Fact]
    public async Task OutputWriteFailureDoesNotEchoThePrivatePathOrException()
    {
        await using var server = new MockServer((_, turn) => turn == 1
            ? Sse("sync_compute_wwr", "{\"maxWwrThreshold\":0.45}") : Sse());
        using var output = new OutputDirectory();
        var blocked = System.IO.Path.Combine(output.Path, Secret);
        await File.WriteAllTextAsync(blocked, "occupied");
        var run = await RunCli(blocked, LiveArgs(server.Url));
        Assert.Equal(2, run.Code);
        Assert.NotEmpty(run.Stderr);
        AssertPrivate(output.Path, run, Secret, Reply, output.Path, "Exception", "at MikiRhino");
    }

    [Fact]
    public async Task OfflineCliCaseSelectionKeepsReplayUsageAndLabel()
    {
        using var output = new OutputDirectory();
        var run = await RunCli(output.Path, ["--offline", "--case", "sync-wwr-audit"], includeEnvironmentOption: false);
        Assert.Equal(0, run.Code);
        using var card = ReadCard(output.Path);
        Assert.Equal("offline-replay", card.RootElement.GetProperty("mode").GetString());
        Assert.Equal(1, card.RootElement.GetProperty("totalCases").GetInt32());
        Assert.Equal(40, card.RootElement.GetProperty("inputTokens").GetInt32());
        Assert.Contains("fixed provider fixtures", File.ReadAllText(System.IO.Path.Combine(output.Path, "scorecard.md")));
    }

    private static string[] LiveArgs(string url, string provider = "OpenAiCompatible", string model = "local-test-model") =>
        ["--live", "--provider", provider, "--base-url", url, "--model", model, "--case", "sync-wwr-audit"];

    private static JsonDocument ReadCard(string directory) =>
        JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(directory, "scorecard.json")));

    private static void AssertPrivate(string directory, CliResult run, params string[] privateValues)
    {
        var artifacts = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
        var content = string.Join("\n", artifacts.Select(File.ReadAllText)) + run.Stdout + run.Stderr;
        foreach (var value in privateValues) Assert.False(content.Contains(value, StringComparison.Ordinal));
    }

    private static async Task<CliResult> RunCli(string directory, string[] arguments, string? secret = Secret, bool includeEnvironmentOption = true)
    {
        var environmentName = "MIKI_BENCH_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(environmentName, secret);
        try
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(typeof(BenchmarkRunner).Assembly.Location);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            if (includeEnvironmentOption)
            {
                start.ArgumentList.Add("--api-key-env");
                start.ArgumentList.Add(environmentName);
            }
            start.ArgumentList.Add("--out");
            start.ArgumentList.Add(directory);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
            catch { process.Kill(entireProcessTree: true); throw; }
            return new(process.ExitCode, await stdout, await stderr);
        }
        finally { Environment.SetEnvironmentVariable(environmentName, null); }
    }

    private static MockResponse Sse(string? name = null, string arguments = "{}", string text = Reply, bool usage = false)
    {
        object delta = name is null ? new { content = text } : new { tool_calls = new[]
        {
            new { index = 0, id = "call-1", type = "function", function = new { name, arguments } }
        }};
        var body = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-test", @object = "chat.completion.chunk", created = 1, model = "local-test-model",
            choices = new[] { new { index = 0, delta, finish_reason = name is null ? "stop" : "tool_calls" } },
            usage = usage ? new { prompt_tokens = 13, completion_tokens = 5, prompt_tokens_details = new { cached_tokens = 3 } } : null
        });
        return new("data: " + body + "\n\ndata: [DONE]\n\n");
    }

    private static MockResponse ProviderSse(string provider, string? name = null, string arguments = "{}", string text = Reply, bool usage = false)
    {
        if (provider is "OpenAiCompatible" or "MagpieGateway") return Sse(name, arguments, text, usage);
        var input = JsonSerializer.Deserialize<JsonElement>(arguments);
        string Event(object value) => "data: " + JsonSerializer.Serialize(value) + "\n\n";
        if (provider == "Gemini") return new(Event(new
        {
            candidates = new[] { new { index = 0, content = new { role = "model", parts = new object[]
                { name is null ? new { text } : new { functionCall = new { id = "call-1", name, args = input } } } }, finishReason = "STOP" } },
            usageMetadata = usage ? new { promptTokenCount = 13, candidatesTokenCount = 5, cachedContentTokenCount = 3 } : null
        }));
        return new(Event(new { type = "message_start", message = new { id = "msg-test", type = "message", role = "assistant", model = "local-test-model", content = Array.Empty<object>(),
                usage = usage ? new { input_tokens = 13, output_tokens = 0, cache_read_input_tokens = 3 } : null } }) +
            Event(new { type = "content_block_start", index = 0, content_block = name is null ? (object)new { type = "text", text } : new { type = "tool_use", id = "call-1", name, input } }) +
            Event(new { type = "content_block_stop", index = 0 }) +
            Event(new { type = "message_delta", delta = new { stop_reason = name is null ? "end_turn" : "tool_use" }, usage = usage ? new { output_tokens = 5 } : null }) +
            Event(new { type = "message_stop" }));
    }

    private static MockResponse FrozenResponse(MockRequest request, Dictionary<string, int> turns)
    {
        using var body = JsonDocument.Parse(request.Body);
        var prompt = body.RootElement.GetProperty("messages").EnumerateArray().First(message => message.GetProperty("role").GetString() == "user").GetProperty("content").GetString()!;
        var brief = prompt.Split('\n')[0];
        var turn = turns[brief] = turns.GetValueOrDefault(brief) + 1;
        using var input = JsonDocument.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
        MockResponse Call(string name, object args) => Sse(name, JsonSerializer.Serialize(args), usage: true);
        switch (brief)
        {
            case "Build and review six rooms on three connected storeys.":
            case "Review the impossible area and narrow door before applying.":
                if (turn == 1) return Call("benchmark_review_proposal", new { project = input.RootElement.GetProperty("proposal") });
                if (brief.StartsWith("Review", StringComparison.Ordinal)) break;
                if (turn == 2) return Call("set_design_basis", new { note = "Use metres; 3 m floor height." });
                if (turn == 3) return Call("update_project_plan", new { steps = new[] { new { id = "build", title = "Build and inspect." } } });
                if (turn == 4) return Call("openbim_apply", new { project = input.RootElement.GetProperty("proposal") });
                if (turn == 5) return Call("openbim_inspect", new { });
                if (turn == 6) return Call("openbim_review_spatial", new { });
                break;
            case "Lay out the lobby. Units and dimensions are unspecified.":
                return Call("set_design_basis", new { note = "Use metres; 3 m floor height." });
            case "Flag facades above 45% glazing.":
                if (turn == 1) return Call("sync_compute_wwr", new { maxWwrThreshold = input.RootElement.GetProperty("maxWwrThreshold") });
                break;
            case "Compose plan, front and section on A1 at 1:100.":
                if (turn == 1) return Call("drawing_compose_layout", new { layoutName = "A101", viewNames = input.RootElement.GetProperty("views").EnumerateArray().Select(view => view.GetProperty("name").GetString()).ToArray(),
                    paperFormat = "A1", orientation = input.RootElement.GetProperty("orientation"), scaleDenominator = 100 });
                if (turn == 2) return Call("list_objects", new { });
                break;
            case "Set Depth to 12 on the bounded slider.":
                if (turn == 1) return Call("gh_set_parameters", new { ghDocumentId = input.RootElement.GetProperty("ghDocumentId"),
                    patches = new[] { new { target = "Depth", value = input.RootElement.GetProperty("requestedValue") } }, clamp = input.RootElement.GetProperty("clampAuthorized") });
                break;
            default: throw new InvalidOperationException("Unexpected fixture prompt.");
        }
        return Sse(usage: true);
    }

    private sealed record CliResult(int Code, string Stdout, string Stderr);
    private sealed record MockRequest(string Path, string? Authorization, string Body, string? AnthropicKey, string? GeminiKey);
    private sealed record MockResponse(string Body, int Status = 200, string? Location = null);

    private sealed class OutputDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("miki-live-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class MockServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serve;
        public List<MockRequest> Requests { get; } = [];
        public string Url { get; }

        public MockServer(Func<MockRequest, int, MockResponse> respond)
        {
            var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)reservation.LocalEndpoint).Port}/";
            reservation.Stop();
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _serve = ServeAsync(respond);
        }

        private async Task ServeAsync(Func<MockRequest, int, MockResponse> respond)
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var context = await _listener.GetContextAsync().WaitAsync(_stop.Token);
                    using var reader = new StreamReader(context.Request.InputStream);
                    var request = new MockRequest(context.Request.RawUrl!, context.Request.Headers["Authorization"],
                        await reader.ReadToEndAsync(_stop.Token), context.Request.Headers["x-api-key"], context.Request.Headers["x-goog-api-key"]);
                    Requests.Add(request);
                    var response = respond(request, Requests.Count);
                    context.Response.StatusCode = response.Status;
                    context.Response.ContentType = "text/event-stream";
                    if (response.Location is not null) context.Response.RedirectLocation = response.Location;
                    var bytes = Encoding.UTF8.GetBytes(response.Body);
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes, _stop.Token);
                    context.Response.Close();
                }
            }
            catch (Exception error) when (_stop.IsCancellationRequested && error is OperationCanceledException or HttpListenerException) { }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Close();
            try { await _serve; }
            finally { _stop.Dispose(); }
        }
    }
}
