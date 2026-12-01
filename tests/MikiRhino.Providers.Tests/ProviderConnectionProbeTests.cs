using System.Net;
using System.Net.Sockets;
using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;

namespace MikiRhino.Providers.Tests;

public sealed class ProviderConnectionProbeTests
{
    [Theory]
    [InlineData(ProviderKind.OpenAiCompatible, "/v1/models", "Authorization: Bearer ephemeral", "{\"data\":[{\"id\":\"a\"}]}")]
    [InlineData(ProviderKind.Anthropic, "/v1/models", "x-api-key: ephemeral", "{\"data\":[{\"id\":\"a\"}]}")]
    [InlineData(ProviderKind.Gemini, "/v1beta/models", "x-goog-api-key: ephemeral", "{\"models\":[{\"name\":\"models/a\"}]}")]
    public async Task UsesProviderDiscoveryAndEphemeralKeyWithoutOverwritingStoredKey(ProviderKind kind, string path, string header, string body)
    {
        using var listener = Start();
        var config = Endpoint(listener, kind);
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync(config.ProfileId, "saved-sentinel");
        var received = ServeAsync(listener, body);
        var result = await ProviderConnectionProbe.TestAsync(config, config, "ephemeral", secrets);
        var request = await received;
        Assert.StartsWith("GET " + path + " HTTP/", request); Assert.Contains(header, request, StringComparison.OrdinalIgnoreCase);
        if (kind == ProviderKind.Anthropic) Assert.Contains("anthropic-version: 2023-06-01", request, StringComparison.OrdinalIgnoreCase);
        Assert.True(result.Ok); Assert.Equal(1, result.ModelCount); Assert.Equal("saved-sentinel", await secrets.GetSecretAsync(config.ProfileId));
    }

    [Fact]
    public async Task OmittedKeyBoundToNormalizedProviderOriginAndPath()
    {
        using var listener = Start();
        var saved = Endpoint(listener, ProviderKind.OpenAiCompatible);
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync(saved.ProfileId, "stored-sentinel");
        var candidates = new[] { saved, new ProviderEndpointConfig(saved.Kind, saved.BaseUrl + "/", allowMissingKeyForLoopback: true),
            new ProviderEndpointConfig(saved.Kind, saved.BaseUrl + "/different", allowMissingKeyForLoopback: true),
            new ProviderEndpointConfig(ProviderKind.Anthropic, saved.BaseUrl, allowMissingKeyForLoopback: true) };
        for (var i = 0; i < candidates.Length; i++)
        {
            var received = ServeAsync(listener, "{\"data\":[]}");
            Assert.True((await ProviderConnectionProbe.TestAsync(candidates[i], saved, null, secrets)).Ok);
            Assert.Equal(i < 2, (await received).Contains("stored-sentinel", StringComparison.Ordinal));
        }
        using var other = Start();
        var next = Endpoint(other, saved.Kind);
        var otherRequest = ServeAsync(other, "{\"data\":[]}");
        Assert.True((await ProviderConnectionProbe.TestAsync(next, saved, null, secrets)).Ok);
        Assert.DoesNotContain("stored-sentinel", await otherRequest);
    }

    [Fact]
    public async Task RejectsRedirectsOversizeMalformedResponsesAndHonorsCancellation()
    {
        using var listener = Start();
        using var destination = Start();
        var config = Endpoint(listener, ProviderKind.OpenAiCompatible);
        var secrets = new InMemorySecretStore();
        foreach (var (status, body) in new[] { ("401 Denied", "body-secret"), ("200 OK", "{\"error\":\"body-secret\"}"),
            ("200 OK", new string('X', 262145)), ("302 Found", "") })
        {
            var received = ServeAsync(listener, body, status, "Location: " + Endpoint(destination, config.Kind).BaseUrl);
            var result = await ProviderConnectionProbe.TestAsync(config, config, "auth-sentinel", secrets);
            Assert.False(result.Ok); Assert.Equal(0, result.ModelCount);
            Assert.DoesNotContain("sentinel", result.ToString()); Assert.DoesNotContain("body-secret", result.ToString());
            Assert.DoesNotContain(config.BaseUrl, result.ToString()); await received;
        }
        Assert.False(destination.Pending());
        using var cancel = new CancellationTokenSource();
        var pending = ProviderConnectionProbe.TestAsync(config, config, "temp", secrets, cancel.Token);
        using var connected = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task ReturnsValidatedModelIdsAndRejectsCredentialReflection()
    {
        using var listener = Start();
        var config = Endpoint(listener, ProviderKind.OpenAiCompatible);
        var secrets = new InMemorySecretStore();
        var received = ServeAsync(listener, "{\"data\":[{\"id\":\"provider/model\",\"display_name\":\"untrusted-secret\"}]}");
        var result = await ProviderConnectionProbe.TestAsync(config, config, "native-secret", secrets);
        Assert.True(result.Ok);
        Assert.Equal("provider/model", Assert.Single(result.Models!).Id);
        Assert.Equal("provider/model", result.Models![0].DisplayName);
        await received;
        foreach (var body in new[] { "{\"data\":[{\"id\":\"echo-native-secret\"}]}",
            "{\"data\":[{\"id\":\"bad\\nmodel\"}]}", "{\"data\":[{\"id\":\"same\"},{\"id\":\"same\"}]}" })
        {
            received = ServeAsync(listener, body);
            result = await ProviderConnectionProbe.TestAsync(config, config, "native-secret", secrets);
            Assert.False(result.Ok); Assert.Null(result.Models);
            Assert.DoesNotContain("native-secret", result.ToString());
            await received;
        }
    }

    private static TcpListener Start()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        return server;
    }
    private static ProviderEndpointConfig Endpoint(TcpListener server, ProviderKind kind) =>
        new(kind, "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, allowMissingKeyForLoopback: true);

    private static async Task<string> ServeAsync(TcpListener listener, string body, string status = "200 OK", string extraHeader = "")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var headers = new StringBuilder();
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line) headers.AppendLine(line);
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n{extraHeader}\r\n" +
            (extraHeader.Length == 0 ? "" : "\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token);
        // The probe may close immediately after the declared size. The fixture need not send an oversized body.
        if (bytes.Length <= 262144) await stream.WriteAsync(bytes, timeout.Token);
        return headers.ToString();
    }
}
