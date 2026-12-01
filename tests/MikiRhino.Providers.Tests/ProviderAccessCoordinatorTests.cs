using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers.Tests;

public sealed class ProviderAccessCoordinatorTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string PathName => Path.Combine(directory.FullName, "magpie-connection.json");

    [Fact]
    public async Task EachTurnFollowsEntireConnectionWithoutWritingThePersistentStore()
    {
        var persistent = new InMemorySecretStore();
        using var oauth = new OAuthTokenStore(persistent);
        var access = new ProviderAccessCoordinator(persistent, new MagpieConnectionReader(PathName), oauth);
        var settings = new WorkspaceSettings { Endpoint = new(ProviderKind.MagpieGateway, MagpieGatewayDiscovery.DefaultBaseUrl) };
        await Write("http://127.0.0.1:11111/v1", "native-one", "group/architecture");
        using var first = await access.ResolveAsync(settings);
        Assert.True(first.FollowingMagpie);
        Assert.Equal("group/architecture", first.Endpoint.ModelId);
        Assert.Equal("native-one", await access.GetSecretAsync(first.Endpoint.ProfileId));
        Assert.Null(await persistent.GetSecretAsync(first.Endpoint.ProfileId));
        await Write("http://localhost:22222/v1", "native-two", "auto/least-cost");
        using var second = await access.ResolveAsync(settings);
        Assert.Equal("http://localhost:22222/v1", second.Endpoint.BaseUrl);
        Assert.Equal("auto/least-cost", second.Endpoint.ModelId);
        Assert.Equal("native-two", await access.GetSecretAsync(second.Endpoint.ProfileId));
        Assert.Equal("native-one", await access.GetSecretAsync(first.Endpoint.ProfileId));
        File.Delete(PathName);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => access.ResolveAsync(settings));
        Assert.DoesNotContain("native-one", error.ToString());
        Assert.DoesNotContain("native-two", JsonSerializer.Serialize(settings));
        second.Dispose();
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.GetSecretAsync(second.Endpoint.ProfileId));
    }

    [Fact]
    public async Task ManualMagpieOverrideIsExplicitLocalAndDoesNotRequireConnectionFile()
    {
        var persistent = new InMemorySecretStore();
        using var oauth = new OAuthTokenStore(persistent);
        var access = new ProviderAccessCoordinator(persistent, new MagpieConnectionReader(PathName), oauth);
        var settings = new WorkspaceSettings { Endpoint = new(ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "user/model", "manual") };
        await persistent.SetSecretAsync("manual", "explicit-key");
        using var resolved = await access.ResolveAsync(settings);
        Assert.False(resolved.FollowingMagpie);
        Assert.Equal("user/model", resolved.Endpoint.ModelId);
        Assert.Equal("explicit-key", await access.GetSecretAsync(resolved.Endpoint.ProfileId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.ResolveAsync(settings with {
            Endpoint = new(ProviderKind.MagpieGateway, "https://remote.example/v1", "user/model", "manual") }));
    }

    [Fact]
    public async Task OAuthLogoutDoesNotFallBackToStoredApiKeyOrAnotherEndpoint()
    {
        var persistent = new InMemorySecretStore();
        using var oauth = new OAuthTokenStore(persistent);
        var profile = new OAuthProviderProfile("openai", "https://identity.example/authorize", "https://identity.example/token", "our-client");
        var endpoint = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://api.example/v1", "model", "bound");
        var settings = new WorkspaceSettings { Endpoint = endpoint, OAuthProfile = profile, OAuthEnabled = true, OAuthApiBaseUrl = endpoint.BaseUrl };
        await persistent.SetSecretAsync("bound", "old-api-key");
        await oauth.SaveAsync("bound", profile, endpoint.BaseUrl, new OAuthTokens("access-sentinel", "refresh-sentinel", DateTimeOffset.UtcNow.AddHours(1), null, profile.Issuer, OAuthProfileBinding.Fingerprint(profile)));
        var access = new ProviderAccessCoordinator(persistent, new MagpieConnectionReader(PathName), oauth);
        using var resolved = await access.ResolveAsync(settings);
        Assert.Equal("access-sentinel", await access.GetSecretAsync(resolved.Endpoint.ProfileId));
        Assert.False(ProviderAccessCoordinator.UsesOAuth(settings, new(ProviderKind.OpenAiCompatible, "https://elsewhere.example/v1")));
        await oauth.ClearAsync("bound");
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.GetSecretAsync(resolved.Endpoint.ProfileId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.ResolveAsync(settings));
        Assert.Equal("old-api-key", await persistent.GetSecretAsync("bound"));
        Assert.Equal("echo [REDACTED]", access.Redact("echo access-sentinel"));
    }

    private Task Write(string baseUrl, string apiKey, string model) => File.WriteAllTextAsync(PathName, JsonSerializer.Serialize(new { baseUrl, apiKey, model }));
    public void Dispose() => directory.Delete(true);
}
