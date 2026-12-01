using System.Diagnostics;
using System.Net;
using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Discovery;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Tests;

public sealed class MagpieGatewayDiscoveryTests
{
    [Fact]
    public async Task NormalizesRootAndParsesModelGroupsWithoutSendingCredentials()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("http://127.0.0.1:8787/v1/models", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.DoesNotContain(request.Headers, header => header.Key.Contains("key", StringComparison.OrdinalIgnoreCase));
            return FakeHttpMessageHandler.Json("""{"object":"list","data":[{"id":"default","group":"architecture","strategy":"fallback"},{"id":"direct-model"}]}""");
        });
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync("http://127.0.0.1:8787", http);
        Assert.True(result.Reachable); Assert.Null(result.ErrorKey);
        Assert.Equal(MagpieGatewayDiscovery.DefaultBaseUrl, result.NormalizedBaseUrl);
        Assert.Equal(new MagpieDiscoveredModel("default", "architecture", "fallback"), result.Models[0]);
        Assert.Equal(new MagpieDiscoveredModel("direct-model"), result.Models[1]);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("http://remote.example/v1")]
    [InlineData("https://remote.example/v1")]
    [InlineData("http://169.254.169.254/v1")]
    [InlineData("http://127.0.0.2/v1")]
    [InlineData("http://127.1/v1")]
    [InlineData("http://localhost.evil/v1")]
    [InlineData("http://user:secret@localhost/v1")]
    [InlineData("http://localhost/v1?key=secret")]
    [InlineData("http://localhost/v1#secret")]
    [InlineData("file:///etc/passwd")]
    public async Task UnsafeTargetsAreRejectedBeforeMakingAnyRequest(string url)
    {
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Network must not be used"));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(url, http);
        Assert.False(result.Reachable); Assert.Equal("magpie.unsafeEndpoint", result.ErrorKey);
        Assert.Equal("", result.NormalizedBaseUrl); Assert.Empty(result.Models); Assert.Equal(0, handler.Calls);
        Assert.DoesNotContain("secret", result.ToString());
    }

    [Fact]
    public async Task PreservesExplicitPathsUsesDefaultAndRefusesRedirectResponses()
    {
        var urls = new List<string>();
        using var handler = new FakeHttpMessageHandler(request =>
        {
            urls.Add(request.RequestUri!.AbsoluteUri);
            var response = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            response.Headers.Location = new Uri("https://remote.example/models");
            return response;
        });
        using var http = new HttpMessageInvoker(handler);
        Assert.False((await MagpieGatewayDiscovery.ProbeAsync("http://[::1]:8787/custom/", http)).Reachable);
        Assert.False((await MagpieGatewayDiscovery.ProbeAsync(null, http)).Reachable);
        Assert.Equal(new[] { "http://[::1]:8787/custom/models", "http://127.0.0.1:8787/v1/models" }, urls);
        using var production = HardenedHttpClientFactory.CreateHandler();
        Assert.False(production.AllowAutoRedirect); Assert.False(production.UseProxy); Assert.False(production.UseCookies);
    }

    [Fact]
    public async Task TimeoutIsBoundedAndCallerCancellationIsPropagated()
    {
        using var handler = new FakeHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return FakeHttpMessageHandler.Json("{}");
        });
        using var http = new HttpMessageInvoker(handler);
        var clock = Stopwatch.StartNew();
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal("magpie.timeout", result.ErrorKey);
        Assert.InRange(clock.Elapsed.TotalSeconds, 1, 4);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MagpieGatewayDiscovery.ProbeAsync(null, http, cancelled.Token));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task KnownAndStreamingBodyCapsAreAppliedBeforeParsing()
    {
        using var oversized = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json(new string('x', MagpieGatewayDiscovery.MaximumResponseBytes + 1)));
        using var http = new HttpClient(oversized);
        Assert.Equal("magpie.responseTooLarge", (await MagpieGatewayDiscovery.ProbeAsync(null, http)).ErrorKey);
        using var streaming = new CountingStream(new byte[MagpieGatewayDiscovery.MaximumResponseBytes + 2048]);
        using var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(streaming) });
        using var invoker = new HttpMessageInvoker(handler);
        Assert.Equal("magpie.responseTooLarge", (await MagpieGatewayDiscovery.ProbeAsync(null, invoker)).ErrorKey);
        Assert.Equal(MagpieGatewayDiscovery.MaximumResponseBytes + 1, streaming.BytesRead);
    }

    [Fact]
    public async Task ATransportThatIgnoresCancellationCannotExtendTheDeadline()
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new FakeHttpMessageHandler((_, _) => pending.Task);
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal("magpie.timeout", result.ErrorKey);
        pending.SetResult(FakeHttpMessageHandler.Json("{\"data\":[]}"));
    }

    [Theory]
    [InlineData("{broken-private-response")]
    [InlineData("{\"data\":null}")]
    [InlineData("{\"data\":[null]}")]
    [InlineData("{\"data\":[{\"id\":\"\"}]}")]
    [InlineData("{\"data\":[{\"id\":\"default\",\"group\":{\"secret\":\"private-value\"}}]}")]
    [InlineData("{\"data\":[{\"id\":\"duplicate\"},{\"id\":\"duplicate\"}]}")]
    public async Task MalformedListsReturnLocalErrorKeysWithoutReflectingRemoteText(string body)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json(body));
        using var http = new HttpMessageInvoker(handler);
        var result = await MagpieGatewayDiscovery.ProbeAsync(null, http);
        Assert.Equal("magpie.invalidResponse", result.ErrorKey); Assert.Empty(result.Models);
        Assert.DoesNotContain("private", result.ToString());
    }

    [Fact]
    public void PresetIsLocalAndDoesNotRequireAnApiKey()
    {
        var preset = Assert.Single(ProviderPresets.All, value => value.Id == "magpie-gateway");
        Assert.Equal(ProviderKind.MagpieGateway, preset.ProviderKind);
        Assert.Equal(MagpieGatewayDiscovery.DefaultBaseUrl, preset.DefaultBaseUrl);
        Assert.Equal("default", preset.SuggestedModelId); Assert.False(preset.RequiresApiKey);
        Assert.NotEqual(preset.Label, preset.LabelZh);
    }

    private sealed class CountingStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        internal int BytesRead { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var length = await base.ReadAsync(buffer[..Math.Min(buffer.Length, 8192)], cancellationToken);
            BytesRead += length;
            return length;
        }
    }
}
