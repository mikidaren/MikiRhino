using System.Diagnostics;
using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers.Tests;

public sealed class MagpieAutoDiscoveryTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string ConnectionPath => Path.Combine(directory.FullName, "magpie-connection.json");
    private readonly InMemorySecretStore secrets = new();

    [Fact]
    public async Task FreshInstallSelectsConnectionFileImmediatelyWithoutRequiringGatewayOrPersistingKey()
    {
        await Write("http://127.0.0.1:19191/v1", "group/architecture", "native-only-sentinel");
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("File selection must not wait for networking"));
        using var http = new HttpMessageInvoker(handler);
        var settingsPath = Path.Combine(directory.FullName, "settings.json");
        var settings = await new SettingsStore(settingsPath).LoadAsync();
        var result = await Discovery(http).DiscoverAsync(settings);
        Assert.NotNull(result);
        Assert.True(result.UsesConnectionFile);
        Assert.Equal(ProviderKind.MagpieGateway, result.Endpoint.Kind);
        Assert.Equal("group/architecture", result.Endpoint.ModelId);
        Assert.Equal(0, handler.Calls);
        await new SettingsStore(settingsPath).SaveAsync(settings with { Endpoint = result.Endpoint });
        Assert.DoesNotContain("native-only-sentinel", await File.ReadAllTextAsync(settingsPath));
        Assert.DoesNotContain("native-only-sentinel", JsonSerializer.Serialize(result));
        Assert.DoesNotContain("native-only-sentinel", result.ToString());
    }

    [Fact]
    public async Task MissingFileSelectsFirstUsableDefaultGatewayModelAndSupportsAnonymousNativeLease()
    {
        using var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Port == 8787
            ? FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"route/first\",\"group\":\"architecture\"},{\"id\":\"second\"}]}")
            : new(HttpStatusCode.NotFound));
        using var http = new HttpMessageInvoker(handler);
        var result = await Discovery(http).DiscoverAsync(new WorkspaceSettings());
        Assert.NotNull(result);
        Assert.False(result.UsesConnectionFile);
        Assert.Equal("route/first", result.Endpoint.ModelId);
        Assert.Equal(2, result.Models.Count);
        using var oauth = new OAuthTokenStore(secrets);
        var access = new ProviderAccessCoordinator(secrets, new MagpieConnectionReader(ConnectionPath), oauth);
        access.UseDiscoveredGateway(result);
        using var lease = await access.ResolveAsync(new WorkspaceSettings { Endpoint = result.Endpoint });
        Assert.True(lease.FollowingMagpie);
        Assert.Null(await access.GetSecretAsync(lease.Endpoint.ProfileId));
    }

    [Fact]
    public async Task DesktopPort3425TakesPriorityWhenBothKnownGatewaysAreUsable()
    {
        using var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Port switch
        {
            3425 => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"desktop/first\"},{\"id\":\"desktop/second\"}]}"),
            8787 => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"legacy\"}]}"),
            _ => new(HttpStatusCode.NotFound)
        });
        using var http = new HttpMessageInvoker(handler);
        var result = await Discovery(http).DiscoverAsync(new WorkspaceSettings());
        Assert.NotNull(result);
        Assert.Equal("http://127.0.0.1:3425/v1", result.Endpoint.BaseUrl);
        Assert.Equal("desktop/first", result.Endpoint.ModelId);
        Assert.Equal(2, result.Models.Count);
    }

    [Theory]
    [InlineData(3425)]
    [InlineData(8787)]
    public async Task KnownGatewayDoesNotWaitForUnresponsiveOtherPorts(int port)
    {
        using var handler = new FakeHttpMessageHandler(async (request, token) =>
        {
            if (request.RequestUri!.Port == port)
                return FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"available\"}]}");
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(HttpStatusCode.NotFound);
        });
        using var http = new HttpMessageInvoker(handler);
        var result = await Discovery(http).DiscoverAsync(new WorkspaceSettings()).WaitAsync(TimeSpan.FromSeconds(1));
        Assert.NotNull(result);
        Assert.Equal($"http://127.0.0.1:{port}/v1", result.Endpoint.BaseUrl);
        Assert.Equal("available", result.Endpoint.ModelId);
    }

    [Fact]
    public async Task ValidManualProviderAndLocalNoKeyChoiceRemainSelected()
    {
        await Write("http://127.0.0.1:8787/v1", "route", "native-only-sentinel");
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("No discovery for a configured provider"));
        using var http = new HttpMessageInvoker(handler);
        var initial = new WorkspaceSettings();
        await secrets.SetSecretAsync(initial.Endpoint.ProfileId, "manual-key");
        Assert.Null(await Discovery(http).DiscoverAsync(initial));
        await secrets.DeleteSecretAsync(initial.Endpoint.ProfileId);
        Assert.Null(await Discovery(http).DiscoverAsync(initial with { Endpoint = new(ProviderKind.OpenAiCompatible, "http://localhost:11434/v1", "qwen", allowMissingKeyForLoopback: true) }));
        Assert.Null(await Discovery(http).DiscoverAsync(initial with { Endpoint = new(ProviderKind.Anthropic, "https://api.anthropic.com", "claude") }));
        Assert.Null(await Discovery(http).DiscoverAsync(initial with { OAuthEnabled = true }));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task AlternatePortsRequireMagpieIdentityAndEmptyOrRedirectedGatewaysAreIgnored()
    {
        using var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Port switch
        {
            3425 => new(HttpStatusCode.NotFound),
            8787 => FakeHttpMessageHandler.Json("{\"data\":[]}"),
            8080 => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"unrelated-server\"}]}"),
            8000 => new(HttpStatusCode.TemporaryRedirect),
            _ => FakeHttpMessageHandler.Json("{\"service\":\"Magpie\",\"data\":[{\"id\":\"route/magpie\"}]}")
        });
        using var http = new HttpMessageInvoker(handler);
        var result = await Discovery(http).DiscoverAsync(new WorkspaceSettings());
        Assert.NotNull(result);
        Assert.Equal("http://127.0.0.1:3000/v1", result.Endpoint.BaseUrl);
        Assert.Equal("route/magpie", result.Endpoint.ModelId);
    }

    [Fact]
    public async Task AbsentOrUnusableGatewayHasOneBoundedDeadlineEvenWhenTransportIgnoresCancellation()
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new FakeHttpMessageHandler((_, _) => pending.Task);
        using var http = new HttpMessageInvoker(handler);
        var timer = Stopwatch.StartNew();
        Assert.Null(await Discovery(http).DiscoverAsync(new WorkspaceSettings()).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.InRange(timer.Elapsed.TotalMilliseconds, 900, 1800);
        pending.SetResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.Equal(5, handler.Calls);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Discovery(http).DiscoverAsync(new WorkspaceSettings(), cancelled.Token));
    }

    [Fact]
    public async Task MalformedConnectionFileNeverDowngradesToAnonymousDiscovery()
    {
        await File.WriteAllTextAsync(ConnectionPath, "{broken-native-only-sentinel");
        using var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Do not bypass invalid credentials"));
        using var http = new HttpMessageInvoker(handler);
        Assert.Null(await Discovery(http).DiscoverAsync(new WorkspaceSettings()));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task DiscoveredLeaseFollowsFileRotationAndDoesNotLeakOldKeyOrReuseAnonymousFallback()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("{\"data\":[{\"id\":\"first\"}]}"));
        using var http = new HttpMessageInvoker(handler);
        var discovered = (await Discovery(http).DiscoverAsync(new WorkspaceSettings()))!;
        using var oauth = new OAuthTokenStore(secrets);
        var access = new ProviderAccessCoordinator(secrets, new MagpieConnectionReader(ConnectionPath), oauth);
        access.UseDiscoveredGateway(discovered);
        var settings = new WorkspaceSettings { Endpoint = discovered.Endpoint };
        Assert.True(access.HasDiscoveredGateway(settings.Endpoint));
        using var anonymous = await access.ResolveAsync(settings);
        await Write("http://127.0.0.1:19191/v1", "route/one", "first-key");
        using var first = await access.ResolveAsync(settings);
        Assert.False(access.HasDiscoveredGateway(settings.Endpoint));
        Assert.Equal("http://127.0.0.1:19191/v1", first.Endpoint.BaseUrl);
        Assert.Equal("first-key", await access.GetSecretAsync(first.Endpoint.ProfileId));
        await Write("http://localhost:19192/v1", "route/two", "second-key");
        var updated = await Discovery(http).DiscoverAsync(settings);
        Assert.Equal("route/two", updated!.Endpoint.ModelId);
        using var second = await access.ResolveAsync(settings);
        Assert.Equal("http://localhost:19192/v1", second.Endpoint.BaseUrl);
        Assert.Equal("second-key", await access.GetSecretAsync(second.Endpoint.ProfileId));
        Assert.Null(await access.GetSecretAsync(anonymous.Endpoint.ProfileId));
        Assert.Equal("first-key", await access.GetSecretAsync(first.Endpoint.ProfileId));
        File.Delete(ConnectionPath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.ResolveAsync(settings));
    }

    private MagpieAutoDiscovery Discovery(HttpMessageInvoker http) => new(new MagpieConnectionReader(ConnectionPath), secrets, http);
    private Task Write(string baseUrl, string model, string apiKey) => File.WriteAllTextAsync(ConnectionPath, JsonSerializer.Serialize(new { baseUrl, model, apiKey }));
    public void Dispose() => directory.Delete(true);
}
