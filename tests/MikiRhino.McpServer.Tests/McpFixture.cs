using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.McpServer.Tests;

internal sealed class McpFixture : IAsyncDisposable
{
    internal FakeTools Tools { get; } = new();
    internal RecordingGate Gate { get; } = new();
    internal McpServerHost Server { get; }
    internal HttpClient Client { get; } = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
    internal string Authorization { get; }
    internal string? SessionId { get; set; }

    internal McpFixture(McpServerOptions? options = null, Func<RecordingGate, ISafetyGate>? gate = null, IToolRegistry? registry = null)
    {
        Server = new McpServerHost(registry ?? Tools, gate?.Invoke(Gate) ?? Gate, 42, options);
        Server.Start();
        using var snippet = JsonDocument.Parse(Server.GetClientSnippet(includeToken: true));
        Authorization = snippet.RootElement.GetProperty("mcpServers").GetProperty("miki-rhino").GetProperty("headers").GetProperty("Authorization").GetString()!;
    }

    internal static object InitializeRequest(string version = McpServerHost.ProtocolVersion) => new
    { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = version, capabilities = new { }, clientInfo = new { name = "tests", version = "1" } } };
    internal static object Call(string tool, object? id = null) => new { jsonrpc = "2.0", id = id ?? 5, method = "tools/call", @params = new { name = tool, arguments = new { } } };
    internal static object Cancel(object id) => new { jsonrpc = "2.0", method = "notifications/cancelled", @params = new { requestId = id } };

    internal async Task InitializeAsync(bool ready = true)
    {
        using var response = await SendAsync(InitializeRequest(), session: "");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        SessionId = Assert.Single(response.Headers.GetValues("Mcp-Session-Id"));
        Assert.Matches("^[A-F0-9]{64}$", SessionId);
        if (ready)
        {
            using var initialized = await SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });
            Assert.Equal(HttpStatusCode.Accepted, initialized.StatusCode);
            Assert.Equal("", await initialized.Content.ReadAsStringAsync());
        }
    }

    internal Task<HttpResponseMessage> SendAsync(object payload, string? session = null) => SendJsonAsync(JsonSerializer.Serialize(payload), session: session);

    internal async Task<HttpResponseMessage> SendJsonAsync(string json, string? session = null, Action<HttpRequestMessage>? configure = null)
    {
        using var request = Create(HttpMethod.Post, session);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        configure?.Invoke(request);
        return await Client.SendAsync(request);
    }

    internal HttpRequestMessage Create(HttpMethod method, string? session = null)
    {
        var request = new HttpRequestMessage(method, Server.Endpoint);
        request.Headers.TryAddWithoutValidation("Authorization", Authorization);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", McpServerHost.ProtocolVersion);
        var effective = session ?? SessionId;
        if (!string.IsNullOrEmpty(effective)) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", effective);
        return request;
    }

    internal async Task<string> RawAsync(string request)
    {
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.ConnectAsync(IPAddress.Loopback, Server.Endpoint!.Port, timeout.Token);
        await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(request), timeout.Token);
        using var reader = new StreamReader(client.GetStream());
        return await reader.ReadToEndAsync(timeout.Token);
    }

    internal string RawHeaders(string extra = "") => $"POST /mcp HTTP/1.1\r\nHost: {Server.Endpoint!.Authority}\r\nAuthorization: {Authorization}\r\nAccept: application/json, text/event-stream\r\nContent-Type: application/json\r\n{extra}";
    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    public async ValueTask DisposeAsync() { await Server.DisposeAsync(); Client.Dispose(); }
}

internal sealed class RecordingGate : ISafetyGate
{
    internal ConcurrentQueue<ApprovalRequest> Requests { get; } = new();
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Func<CancellationToken, Task<bool>> Handler { get; set; } = _ => Task.FromResult(true);
    public Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Enqueue(request); Entered.TrySetResult(); return Handler(cancellationToken);
    }
}

internal sealed class FakeTools : IToolRegistry
{
    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new { type = "object", properties = new { }, additionalProperties = false });
    internal ConcurrentQueue<(string Name, ToolExecutionContext Context)> Calls { get; } = new();
    internal Func<CancellationToken, Task<ToolCallResult>>? Handler { get; set; }
    internal uint ActiveDocument { get; set; } = 42;
    public IReadOnlyList<ToolDescriptor> ListTools() =>
    [new("read", "Read the document", Schema, ReadOnly: true), new("write", "Write geometry", Schema),
     new("export", "Export a file", Schema, ReadOnly: true, Destructive: true),
     new("image", "Read viewport", Schema, ReadOnly: true), new("fail", "Report failure", Schema, ReadOnly: true)];

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (ActiveDocument != context.DocumentSerial) throw new InvalidOperationException("private host diagnostic");
        Calls.Enqueue((name, context));
        return Handler?.Invoke(context.CancellationToken) ?? Task.FromResult(name switch
        {
            "fail" => new ToolCallResult(false, "Tool rejected the operation"),
            "image" => new ToolCallResult(true, "Viewport", "iVBORw0KGgo="),
            _ => new ToolCallResult(true, "ok")
        });
    }
}
