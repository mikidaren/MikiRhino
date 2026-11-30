using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Providers;

namespace MikiRhino.Providers.Tests;

public sealed class ModelProviderRouterTests
{
    private static readonly ChatCompletionRequest History = new([new(ChatRole.User, [new TextPart("existing history")])]);
    private const string Completed = """{"candidates":[{"finishReason":"STOP"}]}""";

    [Theory]
    [InlineData(ProviderKind.OpenAiCompatible, typeof(OpenAiCompatibleProvider))]
    [InlineData(ProviderKind.Anthropic, typeof(AnthropicMessagesProvider))]
    [InlineData(ProviderKind.Gemini, typeof(GeminiProvider))]
    [InlineData(ProviderKind.MagpieGateway, typeof(MagpieGatewayPreset))]
    public void DefaultsRouteEveryProviderKind(ProviderKind kind, Type providerType)
    {
        using var router = new ModelProviderRouter(new InMemorySecretStore());
        Assert.IsType(providerType, router.GetProvider(kind));
    }

    [Theory]
    [InlineData(ProviderKind.Gemini, "https://API.example:443", "https://api.example/v1beta/")]
    [InlineData(ProviderKind.Anthropic, "https://API.example:443/", "https://api.example/v1/")]
    [InlineData(ProviderKind.OpenAiCompatible, "https://API.example:443", "https://api.example/v1/")]
    [InlineData(ProviderKind.MagpieGateway, "http://LOCALHOST:80/", "http://localhost/v1")]
    [InlineData(ProviderKind.Gemini, "https://api.example/custom/", "https://api.example/custom")]
    public void FingerprintsNormalizeEffectiveEndpointsAndExcludeModelAndProfile(ProviderKind kind, string first, string second)
    {
        var fingerprint = ModelProviderRouter.GetEndpointFingerprint(new(kind, first, "model-a", "profile-a"));
        Assert.Equal(fingerprint, ModelProviderRouter.GetEndpointFingerprint(new(kind, second, "model-b", "profile-b")));
        Assert.Matches("^[A-F0-9]{64}$", fingerprint);
        Assert.DoesNotContain("api.example", fingerprint);
    }

    [Fact]
    public void ConfirmationDependsOnProviderAndEndpointIdentity()
    {
        using var router = new ModelProviderRouter(new InMemorySecretStore());
        var current = new ProviderEndpointConfig(ProviderKind.Gemini, "https://first.example/custom");
        var fingerprint = ModelProviderRouter.GetEndpointFingerprint(current);
        Assert.False(router.RequiresEndpointSwitchConfirmation(null, current));
        Assert.False(router.RequiresEndpointSwitchConfirmation(fingerprint, current));
        Assert.True(router.RequiresEndpointSwitchConfirmation(fingerprint, new(ProviderKind.Gemini, "https://second.example/custom")));
        Assert.True(router.RequiresEndpointSwitchConfirmation(fingerprint, new(ProviderKind.Gemini, "https://first.example/other")));
        Assert.True(router.RequiresEndpointSwitchConfirmation(fingerprint, new(ProviderKind.Anthropic, "https://first.example/custom")));
    }

    [Fact]
    public async Task EndpointSwitchBlocksHistoryBeforeSecretsOrHttpUntilExplicitlyConfirmed()
    {
        using var handler = new FakeHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal("profile-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
            Assert.Contains("existing history", await request.Content!.ReadAsStringAsync(cancellationToken));
            return FakeHttpMessageHandler.Sse("data: " + Completed + "\n\n");
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var secrets = new ObservedSecretStore();
        await secrets.SetSecretAsync("selected", "profile-key");
        using var router = new ModelProviderRouter(secrets, [provider]);
        var next = new ProviderEndpointConfig(ProviderKind.Gemini, "https://next.example", "model", "selected");
        var previous = ModelProviderRouter.GetEndpointFingerprint(new(ProviderKind.Gemini, "https://previous.example"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHttpMessageHandler.CollectAsync(router.StreamCompletionAsync(next, History, previous)));
        Assert.Equal("provider.endpointSwitch", error.Data["i18nKey"]);
        Assert.Equal(0, secrets.Reads);
        Assert.Equal(0, handler.Calls);
        var deltas = await FakeHttpMessageHandler.CollectAsync(router.StreamCompletionAsync(next, History, previous, endpointSwitchConfirmed: true));
        Assert.Equal(new CompletedReason("STOP"), Assert.Single(deltas));
        Assert.Equal("selected", secrets.LastProfile);
        Assert.Equal(1, secrets.Reads);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("same")]
    [InlineData("first")]
    [InlineData("empty")]
    public async Task SafeContinuationsDoNotRequireConfirmation(string scenario)
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json(Completed));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync("default", "key");
        using var router = new ModelProviderRouter(secrets, [provider]);
        var config = new ProviderEndpointConfig(ProviderKind.Gemini, "https://next.example/v1beta/", "model");
        var previous = scenario == "first" ? null : ModelProviderRouter.GetEndpointFingerprint(new(ProviderKind.Gemini, scenario == "same" ? "https://next.example:443" : "https://previous.example"));
        var request = scenario == "empty" ? new ChatCompletionRequest([], Stream: false) : History with { Stream = false };
        Assert.Single(await FakeHttpMessageHandler.CollectAsync(router.StreamCompletionAsync(config, request, previous)));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ModelDiscoveryLoadsTheSelectedProfileSecret()
    {
        using var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("selected-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
            return FakeHttpMessageHandler.Json("""{"models":[{"name":"models/test","supportedGenerationMethods":["generateContent"]}]}""");
        });
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync("default", "wrong-key");
        await secrets.SetSecretAsync("selected", "selected-key");
        using var router = new ModelProviderRouter(secrets, [provider]);
        Assert.Equal("models/test", Assert.Single(await router.ListModelsAsync(new(ProviderKind.Gemini, "https://api.example", profileId: "selected"))).Id);
    }

    [Fact]
    public async Task DisposalKeepsInjectedProvidersUsable()
    {
        using var handler = new FakeHttpMessageHandler(_ => FakeHttpMessageHandler.Json("{\"models\":[]}"));
        using var client = new HttpClient(handler);
        using var provider = new GeminiProvider(client);
        var router = new ModelProviderRouter(new InMemorySecretStore(), [provider]);
        router.Dispose();
        Assert.Empty(await provider.ListModelsAsync(new(ProviderKind.Gemini, "https://api.example"), "key"));
    }

    [Fact]
    public async Task DisposalClosesTheDefaultProviders()
    {
        var router = new ModelProviderRouter(new InMemorySecretStore());
        var providers = Enum.GetValues<ProviderKind>().Select(router.GetProvider).ToArray();
        router.Dispose();
        foreach (var provider in providers)
            await Assert.ThrowsAsync<ObjectDisposedException>(() => provider.ListModelsAsync(new(provider.Kind, "http://127.0.0.1:1"), "key"));
    }

    private sealed class ObservedSecretStore : ISecretStore
    {
        private readonly InMemorySecretStore _inner = new();
        public int Reads { get; private set; }
        public string? LastProfile { get; private set; }
        public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
        {
            Reads++;
            LastProfile = profileKey;
            return _inner.GetSecretAsync(profileKey, cancellationToken);
        }
        public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default) => _inner.SetSecretAsync(profileKey, secret, cancellationToken);
        public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default) => _inner.DeleteSecretAsync(profileKey, cancellationToken);
    }
}
