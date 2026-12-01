using System.Text.Json;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers.Tests;

public sealed class MagpieGatewayAuthenticationTests
{
    [Fact]
    public async Task SendsNativeCredentialAsBearerForModelsAndPreservesRouteIds()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("http://127.0.0.1:8787/v1/models", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("native-private-token", request.Headers.Authorization?.Parameter);
            return FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"group/auto\",\"group\":\"architecture\",\"strategy\":\"auto\"}]}");
        });
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http, apiKey: "native-private-token");
        Assert.True(result.Reachable);
        Assert.Equal("group/auto", Assert.Single(result.Models).Id);
        Assert.DoesNotContain("native-private-token", JsonSerializer.Serialize(result));
        Assert.DoesNotContain("native-private-token", result.ToString());
    }

    [Theory]
    [InlineData("native-private-token\r\nInjected: true")]
    [InlineData("native-private-token\n")]
    [InlineData("native-private-token\0")]
    [InlineData("native-private-token\t")]
    [InlineData("native-private-token\u007f")]
    public async Task RejectsControlCharactersBeforeSendingCredentials(string key)
    {
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Must not send a request"));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http, apiKey: key);
        Assert.False(result.Reachable);
        Assert.Equal("magpie.invalidApiKey", result.ErrorKey);
        Assert.Equal(0, handler.Calls);
        Assert.DoesNotContain("native-private-token", result.ToString());
        Assert.DoesNotContain("native-private-token", JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("group")]
    [InlineData("strategy")]
    public async Task ReflectedCredentialsCannotEscapeInDiscoveredMetadata(string field)
    {
        var model = new Dictionary<string, string> { ["id"] = "group/auto", [field] = "prefix-native-private-token-suffix" };
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json(JsonSerializer.Serialize(new { data = new[] { model } })));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http, apiKey: "native-private-token");
        Assert.False(result.Reachable);
        Assert.Equal("magpie.invalidResponse", result.ErrorKey);
        Assert.Empty(result.Models);
        Assert.DoesNotContain("native-private-token", JsonSerializer.Serialize(result));
        Assert.DoesNotContain("native-private-token", result.ToString());
    }

    [Fact]
    public async Task AKeyReflectedInTheEndpointIsRejectedWithoutReflectingIt()
    {
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Must not send a request"));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync("http://localhost/native-private-token", http, apiKey: "native-private-token");
        Assert.False(result.Reachable);
        Assert.Equal("", result.NormalizedBaseUrl);
        Assert.Equal(0, handler.Calls);
        Assert.DoesNotContain("native-private-token", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task CredentialBearingTransportExceptionsReturnOnlySafeErrors()
    {
        using var handler = new FakeHttpMessageHandler(_ => throw new HttpRequestException("native-private-token"));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http, apiKey: "native-private-token");
        Assert.Equal("magpie.unreachable", result.ErrorKey);
        Assert.Empty(result.Models);
        Assert.DoesNotContain("native-private-token", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task CallerCancellationDoesNotReflectCredentialBearingTransportErrors()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new FakeHttpMessageHandler(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException("native-private-token", cancellation.Token);
        });
        using var http = new HttpMessageInvoker(handler);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MagpieGatewayDiscovery.ProbeAsync(null, http, cancellation.Token, apiKey: "native-private-token"));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.DoesNotContain("native-private-token", error.ToString());
    }
}
