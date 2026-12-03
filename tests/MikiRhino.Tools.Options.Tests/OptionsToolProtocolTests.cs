using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.McpServer;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Tools.Options.Tests;

public sealed class OptionsToolProtocolTests
{
    private static JsonElement Present() => JsonSerializer.SerializeToElement(new
    {
        title = "Compare massing", options = new[] { "A", "B" }.Select(code => new
        {
            code, title = "Option " + code, summary = "", metrics = new { gfaM2 = 1000, customMetrics = new Dictionary<string, string> { ["Energy"] = "60 kWh/m²" } },
            sourceKind = "GrasshopperParameters", targetId = "9", parameterValues = new Dictionary<string, double> { ["height"] = code == "A" ? 30 : 45 }
        }).ToArray()
    });

    [Fact]
    public void ToolSchemasAcceptBoundedDictionariesWithoutWeakeningClosedObjects()
    {
        var tools = OptionsToolDefinitions.ForLocale(); var present = tools.Single(x => x.Name == "options_present");
        Assert.True(ToolArgumentValidator.IsValid(Present(), present.Parameters));
        Assert.All(tools, tool => Assert.False(tool.ReadOnly)); Assert.True(tools.Single(x => x.Name == "options_commit").Destructive);
        Assert.All(tools.Where(x => x.Name != "options_commit"), tool => Assert.False(tool.Destructive));
        var schema = JsonSerializer.Deserialize<JsonElement>("""
        {"type":"object","properties":{"values":{"type":"object","minProperties":1,"maxProperties":2,"additionalProperties":{"type":"number"}}},"required":["values"],"additionalProperties":false}
        """);
        string[] invalid = ["{\"values\":{}}", "{\"values\":{\"a\":1,\"b\":2,\"c\":3}}", "{\"values\":{\"a\":1,\"a\":2}}",
            "{\"values\":{\"__proto__\":1}}", "{\"values\":{\"a\":\"bad\"}}", "{\"values\":{\"a\":1},\"unexpected\":true}"];
        foreach (var json in invalid) Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.Deserialize<JsonElement>(json), schema));
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.Deserialize<JsonElement>("{\"values\":{\"a\":1,\"b\":2}}"), schema));
    }

    [Theory]
    [InlineData(ExecutionMode.InteractiveApproval, false)]
    [InlineData(ExecutionMode.InteractiveApproval, true)]
    [InlineData(ExecutionMode.YoloAutoApprove, false)]
    public async Task RealMcpAcceptsPresentationDictionariesAndHonorsCommitMode(ExecutionMode mode, bool approve)
    {
        var registry = new Registry(); var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) =>
        {
            Assert.DoesNotContain("options_commit", registry.Calls);
            approvals.Add(request); return Task.FromResult(approve);
        });
        await using var connection = new Connection(registry, gate);
        await connection.Initialize();
        var presented = await connection.Call("options_present", Present());
        Assert.False(presented.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal("options_present", Assert.Single(registry.Calls)); Assert.Empty(approvals);
        Assert.Equal(45, registry.Arguments!.Value.GetProperty("options")[1].GetProperty("parameterValues").GetProperty("height").GetInt32());
        // The running MCP host observes live mode changes on its existing gate.
        gate.Mode = mode;
        var committed = await connection.Call("options_commit", JsonSerializer.SerializeToElement(new { setId = "set-1", optionId = "option-B" }));
        var automatic = mode == ExecutionMode.YoloAutoApprove;
        var allowed = automatic || approve;
        Assert.Equal(!allowed, committed.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(allowed ? 2 : 1, registry.Calls.Count);
        if (allowed) Assert.Equal("options_commit", registry.Calls[1]);
        if (automatic) Assert.Empty(approvals);
        else
        {
            var approval = Assert.Single(approvals);
            Assert.Equal(ApprovalKind.DestructiveChange, approval.Kind);
            Assert.False(approval.NonBypassable);
        }
    }

    [Fact]
    public async Task RealMcpRejectsUnexpectedAndDuplicateFieldsBeforeApprovalOrDispatch()
    {
        var registry = new Registry(); var approvals = 0;
        await using var connection = new Connection(registry, new SafetyGate(ExecutionMode.InteractiveApproval,
            (_, _) => { approvals++; return Task.FromResult(true); }));
        await connection.Initialize();
        var bad = await connection.Call("options_commit", JsonSerializer.Deserialize<JsonElement>("{\"setId\":\"set-1\",\"optionId\":\"B\",\"skipApproval\":true}"));
        Assert.Equal(-32602, bad.GetProperty("error").GetProperty("code").GetInt32());
        var duplicate = await connection.Send("""
        {"jsonrpc":"2.0","id":20,"method":"tools/call","params":{"name":"options_present","arguments":{"title":"x","title":"y","options":[]}}}
        """);
        Assert.Equal(-32600, duplicate.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Empty(registry.Calls); Assert.Equal(0, approvals);
    }

    [Theory]
    [InlineData(ExecutionMode.InteractiveApproval, false)]
    [InlineData(ExecutionMode.InteractiveApproval, true)]
    [InlineData(ExecutionMode.YoloAutoApprove, false)]
    public async Task RealModelingSessionRoutesOptionsCommitThroughActiveSafetyMode(ExecutionMode mode, bool approve)
    {
        var registry = new Registry(); var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(mode, (request, _) =>
        { approvals.Add(request); Assert.Empty(registry.Calls); return Task.FromResult(approve); });
        var session = new ModelingSession(new CommitProvider(), new InMemorySecretStore(), registry, gate);
        var outcome = await session.RunAsync("Commit reviewed Option B", new(ProviderKind.OpenAiCompatible, "https://example.test/v1", "test"),
            new(42, "Design.3dm", "Meters", .001, "Perspective", 1, 0), new ModelingRunOptions(ArchitecturalMode: false, MaxModelCalls: 1));
        var automatic = mode == ExecutionMode.YoloAutoApprove;
        if (automatic || approve)
        {
            Assert.Equal("options_commit", Assert.Single(registry.Calls));
            Assert.Equal(0, outcome.Metrics.ToolErrors);
            Assert.Equal("limitReached", outcome.Outcome); // Fixture emits one tool call and deliberately has no final answer.
        }
        else
        {
            Assert.Equal("declined", outcome.Outcome);
            Assert.Empty(registry.Calls);
        }
        if (automatic) Assert.Empty(approvals);
        else
        {
            var approval = Assert.Single(approvals);
            Assert.Equal(ApprovalKind.DestructiveChange, approval.Kind); Assert.False(approval.NonBypassable);
            Assert.Contains("options_commit", approval.Description); Assert.Contains("option-B", approval.Description);
        }
    }

    private sealed class CommitProvider : IModelProvider
    {
        public ProviderKind Kind => ProviderKind.OpenAiCompatible;
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);
        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey,
            ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield(); cancellationToken.ThrowIfCancellationRequested();
            yield return new ToolCallDelta(0, "commit-1", "options_commit", "{\"setId\":\"set-1\",\"optionId\":\"option-B\"}");
            yield return new CompletedReason("tool_calls");
        }
    }

    private sealed class Registry : IToolRegistry
    {
        internal List<string> Calls { get; } = [];
        internal JsonElement? Arguments { get; private set; }
        public IReadOnlyList<ToolDescriptor> ListTools() => OptionsToolDefinitions.ForLocale();
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); Assert.Equal(42U, context.DocumentSerial);
            Calls.Add(name); Arguments = arguments.Clone(); return Task.FromResult(new ToolCallResult(true, "{}"));
        }
    }

    private sealed class Connection : IAsyncDisposable
    {
        private readonly McpServerHost _server;
        private readonly HttpClient _client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        private readonly string _authorization;
        private string? _session;
        internal Connection(IToolRegistry tools, ISafetyGate gate)
        {
            _server = new(tools, gate, 42, new McpServerOptions { RequireApprovalForWrites = false }); _server.Start();
            using var snippet = JsonDocument.Parse(_server.GetClientSnippet(includeToken: true));
            _authorization = snippet.RootElement.GetProperty("mcpServers").GetProperty("miki-rhino").GetProperty("headers").GetProperty("Authorization").GetString()!;
        }
        internal async Task Initialize()
        {
            using var initialized = await Request(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new
            { protocolVersion = McpServerHost.ProtocolVersion, capabilities = new { }, clientInfo = new { name = "options-tests", version = "1" } } }));
            Assert.Equal(HttpStatusCode.OK, initialized.StatusCode); _session = Assert.Single(initialized.Headers.GetValues("Mcp-Session-Id"));
            using var ready = await Request("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"); Assert.Equal(HttpStatusCode.Accepted, ready.StatusCode);
        }
        internal Task<JsonElement> Call(string name, JsonElement args) => Send(JsonSerializer.Serialize(new
        { jsonrpc = "2.0", id = Guid.NewGuid().ToString("N"), method = "tools/call", @params = new { name, arguments = args } }));
        internal async Task<JsonElement> Send(string json)
        { using var response = await Request(json); return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync()); }
        private async Task<HttpResponseMessage> Request(string json)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _server.Endpoint);
            request.Headers.TryAddWithoutValidation("Authorization", _authorization);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", McpServerHost.ProtocolVersion);
            if (_session is not null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json"); return await _client.SendAsync(request);
        }
        public async ValueTask DisposeAsync() { await _server.DisposeAsync(); _client.Dispose(); }
    }
}
