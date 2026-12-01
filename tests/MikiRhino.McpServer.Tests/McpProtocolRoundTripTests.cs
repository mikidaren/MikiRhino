using System.Net;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.McpServer.Tests;

public sealed class McpProtocolRoundTripTests
{
    [Fact]
    public async Task InitializeNegotiateReadyListAndReadRoundTrip()
    {
        await using var fixture = new McpFixture();
        using var initialize = await fixture.SendAsync(McpFixture.InitializeRequest("2099-01-01"));
        var initialized = await McpFixture.JsonAsync(initialize);
        Assert.Equal("2.0", initialized.GetProperty("jsonrpc").GetString());
        Assert.Equal(McpServerHost.ProtocolVersion, initialized.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("miki-rhino", initialized.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("0.2.0", initialized.GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());
        Assert.Equal(McpServerHost.ProtocolVersion, Assert.Single(initialize.Headers.GetValues("MCP-Protocol-Version")));
        fixture.SessionId = Assert.Single(initialize.Headers.GetValues("Mcp-Session-Id"));
        using var ready = await fixture.SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });
        Assert.Equal(HttpStatusCode.Accepted, ready.StatusCode);
        using var list = await fixture.SendAsync(new { jsonrpc = "2.0", id = "list", method = "tools/list" });
        var tools = (await McpFixture.JsonAsync(list)).GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(fixture.Tools.ListTools().Count, tools.Length);
        Assert.True(tools.Single(tool => tool.GetProperty("name").GetString() == "read").GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        var export = tools.Single(tool => tool.GetProperty("name").GetString() == "export");
        Assert.False(export.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.True(export.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.Equal("object", export.GetProperty("inputSchema").GetProperty("type").GetString());
        using var read = await fixture.SendAsync(McpFixture.Call("read"));
        Assert.False((await McpFixture.JsonAsync(read)).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Empty(fixture.Gate.Requests);
        Assert.Equal(42U, Assert.Single(fixture.Tools.Calls).Context.DocumentSerial);
    }

    [Fact]
    public async Task SessionsAndVersionAreValidatedAndMarchClientsCanOmitVersionHeader()
    {
        await using var fixture = new McpFixture();
        const string ping = "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}";
        using var missing = await fixture.SendJsonAsync(ping);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var unknown = await fixture.SendJsonAsync(ping, session: "unknown");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        await fixture.InitializeAsync(ready: false);
        using var earlyPing = await fixture.SendJsonAsync(ping);
        Assert.Equal(HttpStatusCode.OK, earlyPing.StatusCode);
        using var earlyTool = await fixture.SendAsync(McpFixture.Call("read"));
        Assert.Equal(-32002, (await McpFixture.JsonAsync(earlyTool)).GetProperty("error").GetProperty("code").GetInt32());
        using var mismatch = await fixture.SendJsonAsync(ping, configure: request =>
        { request.Headers.Remove("MCP-Protocol-Version"); request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", "2025-06-18"); });
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        using var olderClient = await fixture.SendJsonAsync(ping, configure: request => request.Headers.Remove("MCP-Protocol-Version"));
        Assert.Equal(HttpStatusCode.OK, olderClient.StatusCode);
        using var get = fixture.Create(HttpMethod.Get);
        using var noSse = await fixture.Client.SendAsync(get);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, noSse.StatusCode);
        using var again = await fixture.SendAsync(McpFixture.InitializeRequest());
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Theory]
    [InlineData("write", true)]
    [InlineData("write", false)]
    [InlineData("export", true)]
    [InlineData("export", false)]
    public async Task EveryWriteAndGeometryReadOnlyExportTraversesApproval(string tool, bool approved)
    {
        await using var fixture = new McpFixture();
        fixture.Gate.Handler = _ =>
        {
            Assert.Empty(fixture.Tools.Calls); // Approval precedes any host invocation/Undo ownership.
            return Task.FromResult(approved);
        };
        await fixture.InitializeAsync();
        using var response = await fixture.SendAsync(McpFixture.Call(tool));
        var result = (await McpFixture.JsonAsync(response)).GetProperty("result");
        Assert.Equal(!approved, result.GetProperty("isError").GetBoolean());
        Assert.Equal(approved ? 1 : 0, fixture.Tools.Calls.Count);
        var approval = Assert.Single(fixture.Gate.Requests);
        Assert.True(approval.NonBypassable);
        Assert.Contains(tool, approval.Description);
        Assert.Contains("{}", approval.Description);
    }

    [Fact]
    public async Task DefaultExternalApprovalsCannotInheritYoloAndExportsNeverAutoApprove()
    {
        await using var safe = new McpFixture(gate: recorder => new SafetyGate(ExecutionMode.YoloAutoApprove, recorder.RequestApprovalAsync));
        safe.Gate.Handler = _ => Task.FromResult(false);
        await safe.InitializeAsync();
        using var denied = await safe.SendAsync(McpFixture.Call("write"));
        Assert.True((await McpFixture.JsonAsync(denied)).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Single(safe.Gate.Requests);
        Assert.Empty(safe.Tools.Calls);

        await using var optedIn = new McpFixture(new() { RequireApprovalForWrites = false }, recorder => new SafetyGate(ExecutionMode.YoloAutoApprove, recorder.RequestApprovalAsync));
        optedIn.Gate.Handler = _ => Task.FromResult(false);
        await optedIn.InitializeAsync();
        using var allowed = await optedIn.SendAsync(McpFixture.Call("write"));
        Assert.False((await McpFixture.JsonAsync(allowed)).GetProperty("result").GetProperty("isError").GetBoolean());
        using var export = await optedIn.SendAsync(McpFixture.Call("export"));
        Assert.True((await McpFixture.JsonAsync(export)).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Single(optedIn.Tools.Calls);
        Assert.Equal(ApprovalKind.DestructiveChange, Assert.Single(optedIn.Gate.Requests).Kind);
    }

    [Fact]
    public async Task OptOutStillInvokesTheSuppliedGate()
    {
        await using var fixture = new McpFixture(new() { RequireApprovalForWrites = false });
        fixture.Gate.Handler = _ => Task.FromResult(false);
        await fixture.InitializeAsync();
        using var response = await fixture.SendAsync(McpFixture.Call("write"));
        Assert.True((await McpFixture.JsonAsync(response)).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(ApprovalKind.ToolWrite, Assert.Single(fixture.Gate.Requests).Kind);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"missing\"}", -32601)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"missing\"}}", -32602)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"write\",\"arguments\":[]}}", -32602)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"write\",\"arguments\":{\"unexpected\":true}}}", -32602)]
    [InlineData("{\"jsonrpc\":\"1.0\",\"id\":7,\"method\":\"ping\"}", -32600)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}", -32600)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":true,\"method\":\"ping\"}", -32600)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\",\"method\":\"tools/list\"}", -32600)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"write\",\"arguments\":{\"x\":1,\"x\":2}}}", -32600)]
    [InlineData("[]", -32600)]
    [InlineData("{bad json", -32700)]
    public async Task InvalidMessagesNeverReachTheGateOrHost(string json, int expectedCode)
    {
        await using var fixture = new McpFixture();
        await fixture.InitializeAsync();
        using var response = await fixture.SendJsonAsync(json);
        Assert.Equal(expectedCode, (await McpFixture.JsonAsync(response)).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Empty(fixture.Gate.Requests);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task MarchBatchesReplyOnlyToRequestsAndInitializeCannotBeBatched()
    {
        await using var fixture = new McpFixture();
        using var invalidInit = await fixture.SendAsync(new[] { McpFixture.InitializeRequest() });
        Assert.Equal(HttpStatusCode.BadRequest, invalidInit.StatusCode);
        Assert.False(invalidInit.Headers.Contains("Mcp-Session-Id"));
        await fixture.InitializeAsync();
        using var mixed = await fixture.SendJsonAsync("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"notifications/unknown\"},{\"jsonrpc\":\"2.0\",\"id\":\"read\",\"method\":\"tools/call\",\"params\":{\"name\":\"read\"}}]");
        var replies = await McpFixture.JsonAsync(mixed);
        Assert.Equal(2, replies.GetArrayLength());
        Assert.Equal(1, replies[0].GetProperty("id").GetInt32());
        Assert.Equal("read", replies[1].GetProperty("id").GetString());
        using var notifications = await fixture.SendJsonAsync("[{\"jsonrpc\":\"2.0\",\"method\":\"notifications/unknown\"},{\"jsonrpc\":\"2.0\",\"method\":\"tools/call\",\"params\":{\"name\":\"write\"}}]");
        Assert.Equal(HttpStatusCode.Accepted, notifications.StatusCode);
        Assert.Equal("", await notifications.Content.ReadAsStringAsync());
        using var clientResponse = await fixture.SendJsonAsync("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}");
        Assert.Equal(HttpStatusCode.Accepted, clientResponse.StatusCode);
        Assert.Single(fixture.Tools.Calls);
        Assert.Empty(fixture.Gate.Requests);
    }

    [Fact]
    public async Task ToolFailuresAndViewportImagesUseStandardContent()
    {
        await using var fixture = new McpFixture();
        await fixture.InitializeAsync();
        using var failure = await fixture.SendAsync(McpFixture.Call("fail"));
        Assert.True((await McpFixture.JsonAsync(failure)).GetProperty("result").GetProperty("isError").GetBoolean());
        using var image = await fixture.SendAsync(McpFixture.Call("image"));
        var content = (await McpFixture.JsonAsync(image)).GetProperty("result").GetProperty("content");
        Assert.Equal("text", content[0].GetProperty("type").GetString());
        Assert.Equal("image", content[1].GetProperty("type").GetString());
        Assert.Equal("image/png", content[1].GetProperty("mimeType").GetString());
    }

    [Fact]
    public async Task DocumentSwitchDuringApprovalCannotDispatchIntoTheNewDocument()
    {
        await using var fixture = new McpFixture();
        fixture.Gate.Handler = _ => { fixture.Tools.ActiveDocument = 43; return Task.FromResult(true); };
        await fixture.InitializeAsync();
        using var response = await fixture.SendAsync(McpFixture.Call("write"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private host diagnostic", text);
        Assert.True(JsonSerializer.Deserialize<JsonElement>(text).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task CancellationIsSessionScopedAndCancelsApprovalWithoutInvocation()
    {
        await using var fixture = new McpFixture();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Gate.Handler = async token =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); return true; }
            finally { cancelled.TrySetResult(); }
        };
        await fixture.InitializeAsync();
        var firstSession = fixture.SessionId;
        var call = fixture.SendAsync(McpFixture.Call("write", "pending"));
        await fixture.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await fixture.InitializeAsync();
        using var wrongSession = await fixture.SendAsync(McpFixture.Cancel("pending"));
        Assert.Equal(HttpStatusCode.Accepted, wrongSession.StatusCode);
        Assert.False(cancelled.Task.IsCompleted);
        using var duplicate = await fixture.SendAsync(McpFixture.Call("write", "pending"), session: firstSession);
        Assert.Equal(-32600, (await McpFixture.JsonAsync(duplicate)).GetProperty("error").GetProperty("code").GetInt32());
        using var cancel = await fixture.SendAsync(McpFixture.Cancel("pending"), session: firstSession);
        Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
        using var original = await call;
        Assert.Equal(HttpStatusCode.Accepted, original.StatusCode);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task CancellationMatchesDecodedStringIds()
    {
        await using var fixture = new McpFixture();
        fixture.Gate.Handler = async token => { await Task.Delay(Timeout.InfiniteTimeSpan, token); return true; };
        await fixture.InitializeAsync();
        var call = fixture.SendJsonAsync("{\"jsonrpc\":\"2.0\",\"id\":\"\\u0061\",\"method\":\"tools/call\",\"params\":{\"name\":\"write\"}}");
        await fixture.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        using var cancel = await fixture.SendAsync(McpFixture.Cancel("a"));
        using var response = await call.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteOrStopCancelsPendingApprovalEvenIfHandlerIgnoresToken(bool stop)
    {
        await using var fixture = new McpFixture();
        var approveLater = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Gate.Handler = _ => approveLater.Task;
        await fixture.InitializeAsync();
        var call = fixture.SendAsync(McpFixture.Call("write"));
        await fixture.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (stop) await fixture.Server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        else
        {
            using var delete = fixture.Create(HttpMethod.Delete);
            using var response = await fixture.Client.SendAsync(delete);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        using var original = await call;
        Assert.Equal(HttpStatusCode.Accepted, original.StatusCode);
        approveLater.TrySetResult(true);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task ShutdownHasADeadlineForNonCooperativeRegistry()
    {
        await using var fixture = new McpFixture(new() { ShutdownTimeout = TimeSpan.FromMilliseconds(150) });
        var invoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Tools.Handler = _ => { invoked.TrySetResult(); return finish.Task; };
        await fixture.InitializeAsync();
        var call = fixture.SendAsync(McpFixture.Call("read"));
        await invoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try
        {
            await fixture.Server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            await Assert.ThrowsAsync<HttpRequestException>(() => call);
            Assert.True(Assert.Single(fixture.Tools.Calls).Context.CancellationToken.IsCancellationRequested);
        }
        finally { finish.TrySetResult(new(true, "finished")); }
    }
}
