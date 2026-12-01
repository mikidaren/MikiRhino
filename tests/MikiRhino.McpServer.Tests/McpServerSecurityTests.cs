using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MikiRhino.McpServer.Tests;

public sealed class McpServerSecurityTests
{
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("192.168.1.1")]
    [InlineData("example.com")]
    [InlineData("localhost")]
    [InlineData("::1")]
    [InlineData("127.0.0.2")]
    public void RejectsEveryBindExceptCanonicalIpv4Loopback(string address) =>
        Assert.Throws<InvalidOperationException>(() => new McpServerHost(new FakeTools(), new RecordingGate(), 42, new() { BindAddress = address }));

    [Fact]
    public async Task IsOffUntilStartedAndRequiresBoundDocument()
    {
        await using var server = new McpServerHost(new FakeTools(), new RecordingGate(), 42);
        Assert.Null(server.Endpoint);
        Assert.Throws<InvalidOperationException>(() => server.GetClientSnippet());
        Assert.Throws<InvalidOperationException>(() => new McpServerHost(new FakeTools(), new RecordingGate(), 0));
        Assert.True(new McpServerOptions().RequireApprovalForWrites);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("GET")]
    [InlineData("DELETE")]
    [InlineData("OPTIONS")]
    public async Task EveryMcpMethodRequiresAuthenticationBeforeRevealingSessionState(string method)
    {
        await using var fixture = new McpFixture();
        using var request = fixture.Create(new HttpMethod(method), "unknown-session");
        request.Headers.Remove("Authorization");
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    [Fact]
    public async Task WrongTokensOfDifferentLengthsAndPositionsNeverAuthenticate()
    {
        await using var fixture = new McpFixture();
        var token = fixture.Authorization[7..];
        foreach (var candidate in new[] { "", "Basic " + token, "Bearer short", "Bearer " + token + "x",
            "Bearer Z" + token[1..], "Bearer " + token[..32] + "Z" + token[33..], "Bearer " + token[..^1] + "Z" })
        {
            using var request = fixture.Create(HttpMethod.Get);
            request.Headers.Remove("Authorization");
            if (candidate.Length != 0) request.Headers.TryAddWithoutValidation("Authorization", candidate);
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("", await response.Content.ReadAsStringAsync());
        }
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task EachServerRunHasAnIndependentUnlogged256BitCredential()
    {
        await using var first = new McpFixture();
        await using var second = new McpFixture();
        Assert.NotEqual(first.Authorization, second.Authorization);
        Assert.Matches("^Bearer [A-F0-9]{64}$", first.Authorization);
        Assert.DoesNotContain(first.Authorization[7..], first.Server.GetClientSnippet());
        using var request = second.Create(HttpMethod.Get);
        request.Headers.Remove("Authorization");
        request.Headers.TryAddWithoutValidation("Authorization", first.Authorization);
        using var response = await second.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("https://attacker.example")]
    [InlineData("null")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://127.0.0.1.evil.example")]
    public async Task RejectsForeignOrOpaqueOrigins(string origin)
    {
        await using var fixture = new McpFixture();
        using var response = await fixture.SendJsonAsync(JsonSerializer.Serialize(McpFixture.InitializeRequest()), configure: request => request.Headers.TryAddWithoutValidation("Origin", origin));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AllowsExactSameOriginAndRejectsRebindingHost()
    {
        await using var fixture = new McpFixture();
        var json = JsonSerializer.Serialize(McpFixture.InitializeRequest());
        using var allowed = await fixture.SendJsonAsync(json, configure: request => request.Headers.TryAddWithoutValidation("Origin", fixture.Server.Endpoint!.GetLeftPart(UriPartial.Authority)));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        using var denied = await fixture.SendJsonAsync(json, configure: request => request.Headers.Host = "attacker.example:" + fixture.Server.Endpoint!.Port);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("text/event-stream")]
    [InlineData("application/json;q=0, text/event-stream")]
    public async Task RequiresBothResponseMediaTypes(string? accept)
    {
        await using var fixture = new McpFixture();
        using var response = await fixture.SendJsonAsync("{}", configure: request =>
        {
            request.Headers.Remove("Accept");
            if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        });
        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    [Fact]
    public async Task RejectsNonJsonAndOversizedBodiesBeforeDispatch()
    {
        await using var fixture = new McpFixture(new() { MaxRequestBytes = 256 });
        using var wrongType = await fixture.SendJsonAsync("{}", configure: request => request.Content!.Headers.ContentType = new("text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        using var tooBig = await fixture.SendJsonAsync(new string('x', 257));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Theory]
    [InlineData("Content-Length: 2\r\nContent-Length: 2\r\n", "{}", 400)]
    [InlineData("Content-Length: 2\r\nTransfer-Encoding: chunked\r\n", "{}", 400)]
    [InlineData("Content-Length: -1\r\n", "", 400)]
    [InlineData("Transfer-Encoding: chunked\r\n", "-1\r\n", 400)]
    [InlineData("Transfer-Encoding: chunked\r\n", "100001\r\n", 413)]
    [InlineData("", "", 411)]
    public async Task RejectsAmbiguousOrInvalidHttpFraming(string headers, string body, int status)
    {
        await using var fixture = new McpFixture();
        var response = await fixture.RawAsync(fixture.RawHeaders(headers) + "\r\n" + body);
        Assert.StartsWith($"HTTP/1.1 {status} ", response);
        Assert.Empty(fixture.Tools.Calls);
    }

    [Fact]
    public async Task SupportsChunkedHttpClientRequests()
    {
        await using var fixture = new McpFixture();
        using var request = fixture.Create(HttpMethod.Post);
        request.Content = JsonContent.Create(McpFixture.InitializeRequest());
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Mcp-Session-Id"));
    }

    [Fact]
    public async Task BoundsHeadersAndSlowIncompleteRequests()
    {
        await using var fixture = new McpFixture(new() { RequestTimeout = TimeSpan.FromMilliseconds(150) });
        var oversized = await fixture.RawAsync(fixture.RawHeaders("X-Large: " + new string('x', 17000) + "\r\nContent-Length: 2\r\n") + "\r\n{}");
        Assert.StartsWith("HTTP/1.1 431 ", oversized);
        var incomplete = await fixture.RawAsync("POST /mcp HTTP/1.1\r\n");
        Assert.StartsWith("HTTP/1.1 408 ", incomplete);
    }

    [Fact]
    public async Task BoundsSessionsAndReleasesCapacityOnDelete()
    {
        await using var fixture = new McpFixture(new() { MaxSessions = 1 });
        await fixture.InitializeAsync();
        using var full = await fixture.SendAsync(McpFixture.InitializeRequest(), session: "");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, full.StatusCode);
        using var delete = fixture.Create(HttpMethod.Delete);
        using var deleted = await fixture.Client.SendAsync(delete);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var unknown = await fixture.SendAsync(new { jsonrpc = "2.0", id = 2, method = "ping" });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        await fixture.InitializeAsync();
    }

    [Fact]
    public async Task ShutdownClosesSlowConnectionsAndReleasesThePort()
    {
        await using var fixture = new McpFixture();
        using var slow = new TcpClient();
        await slow.ConnectAsync(IPAddress.Loopback, fixture.Server.Endpoint!.Port);
        await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes("POST /mcp HTTP/1.1\r\n"));
        await fixture.Server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        using var next = new TcpClient();
        await Assert.ThrowsAsync<SocketException>(() => next.ConnectAsync(IPAddress.Loopback, fixture.Server.Endpoint.Port));
        Assert.Throws<InvalidOperationException>(() => fixture.Server.Start());
        Assert.Throws<InvalidOperationException>(() => fixture.Server.GetClientSnippet(includeToken: true));
    }
}
