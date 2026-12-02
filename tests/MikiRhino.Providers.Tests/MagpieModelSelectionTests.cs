using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers.Tests;

public sealed class MagpieModelSelectionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string ConnectionPath => Path.Combine(directory.FullName, "magpie-connection.json");
    private readonly InMemorySecretStore secrets = new();

    [Fact]
    public async Task UiModelSelectionSurvivesAutoSyncCredentialResolutionAndRestartWithoutCopyingSecrets()
    {
        await Write("http://127.0.0.1:8787/v1", "route/source", "native-only-sentinel");
        using var oauth = new OAuthTokenStore(secrets);
        var access = Coordinator(oauth);
        var selected = await access.CaptureMagpieModelSelectionAsync(new WorkspaceSettings
        { Endpoint = new(ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "route/designer") });
        Assert.NotNull(selected.MagpieModelSourceFingerprint);
        var store = new SettingsStore(Path.Combine(directory.FullName, "settings.json"));
        await store.SaveAsync(selected);
        var restored = await store.LoadAsync();
        var discovery = await new MagpieAutoDiscovery(new(ConnectionPath), secrets).DiscoverAsync(restored);
        Assert.Equal("route/designer", discovery!.Endpoint.ModelId);
        using var lease = await Coordinator(oauth).ResolveAsync(restored);
        Assert.Equal("route/designer", lease.Endpoint.ModelId);
        Assert.DoesNotContain("native-only-sentinel", JsonSerializer.Serialize(restored));
        Assert.DoesNotContain("native-only-sentinel", JsonSerializer.Serialize(discovery));
    }

    [Fact]
    public async Task MagpieModelOrBaseRotationSupersedesUiChoiceWhileKeyRotationPreservesIt()
    {
        await Write("http://127.0.0.1:8787/v1", "route/source", "native-first");
        using var oauth = new OAuthTokenStore(secrets);
        var access = Coordinator(oauth);
        var selected = await access.CaptureMagpieModelSelectionAsync(new WorkspaceSettings
        { Endpoint = new(ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "route/designer") });
        await Write("http://127.0.0.1:8787/v1", "route/source", "native-rotated");
        using var keyRotation = await access.ResolveAsync(selected);
        Assert.Equal("route/designer", keyRotation.Endpoint.ModelId);
        Assert.Equal("native-rotated", await access.GetSecretAsync(keyRotation.Endpoint.ProfileId));
        await Write("http://127.0.0.1:8787/v1", "route/new-source", "native-rotated");
        using var modelRotation = await access.ResolveAsync(selected);
        Assert.Equal("route/new-source", modelRotation.Endpoint.ModelId);
        var modelDiscovery = await new MagpieAutoDiscovery(new(ConnectionPath), secrets).DiscoverAsync(selected);
        Assert.Equal("route/new-source", modelDiscovery!.Endpoint.ModelId);
        Assert.Null(modelDiscovery.ModelSelectionSourceFingerprint);
        await Write("http://localhost:19191/v1", "route/source", "native-new-endpoint");
        using var endpointRotation = await access.ResolveAsync(selected);
        Assert.Equal("http://localhost:19191/v1", endpointRotation.Endpoint.BaseUrl);
        Assert.Equal("route/source", endpointRotation.Endpoint.ModelId);
        Assert.Equal("native-new-endpoint", await access.GetSecretAsync(endpointRotation.Endpoint.ProfileId));
    }

    [Fact]
    public async Task GatewayChoiceSurvivesReconnectAndListReorderingAndRetiresWhenModelDisappears()
    {
        var body = "{\"data\":[{\"id\":\"first\"},{\"id\":\"selected\"}]}";
        using var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Port == 8787
            ? FakeHttpMessageHandler.Json(body) : new(HttpStatusCode.NotFound));
        using var http = new HttpMessageInvoker(handler);
        var discovery = new MagpieAutoDiscovery(new(ConnectionPath), secrets, http);
        var initial = (await discovery.DiscoverAsync(new WorkspaceSettings()))!;
        using var oauth = new OAuthTokenStore(secrets);
        var access = Coordinator(oauth);
        access.UseDiscoveredGateway(initial);
        var settings = await access.CaptureMagpieModelSelectionAsync(new WorkspaceSettings
        { Endpoint = new(ProviderKind.MagpieGateway, initial.Endpoint.BaseUrl, "selected") });
        var store = new SettingsStore(Path.Combine(directory.FullName, "settings.json"));
        await store.SaveAsync(settings);
        settings = await store.LoadAsync();
        body = "{\"data\":[{\"id\":\"new-first\"},{\"id\":\"selected\"}]}";
        var reconnect = (await discovery.DiscoverAsync(settings))!;
        Assert.Equal("selected", reconnect.Endpoint.ModelId);
        var restarted = Coordinator(oauth);
        restarted.UseDiscoveredGateway(reconnect);
        using var lease = await restarted.ResolveAsync(settings);
        Assert.Equal("selected", lease.Endpoint.ModelId);
        Assert.Null(await restarted.GetSecretAsync(lease.Endpoint.ProfileId));
        body = "{\"data\":[{\"id\":\"replacement\"}]}";
        var replaced = (await discovery.DiscoverAsync(settings))!;
        Assert.Equal("replacement", replaced.Endpoint.ModelId);
        Assert.Null(replaced.ModelSelectionSourceFingerprint);
        await Write(initial.Endpoint.BaseUrl, "route/from-magpie", "new-native-key");
        var following = (await discovery.DiscoverAsync(settings))!;
        Assert.Equal("route/from-magpie", following.Endpoint.ModelId);
        Assert.Null(following.ModelSelectionSourceFingerprint);
        using var fileLease = await restarted.ResolveAsync(settings);
        Assert.Equal("route/from-magpie", fileLease.Endpoint.ModelId);
        Assert.Equal("new-native-key", await restarted.GetSecretAsync(fileLease.Endpoint.ProfileId));
    }

    [Fact]
    public async Task AppearanceSaveCannotReanchorAnOldSelectionAfterMagpieChangesItsModel()
    {
        await Write("http://127.0.0.1:8787/v1", "source", "native-key");
        using var oauth = new OAuthTokenStore(secrets);
        var access = Coordinator(oauth);
        var selected = await access.CaptureMagpieModelSelectionAsync(new WorkspaceSettings
        { Endpoint = new(ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "selected") });
        await Write("http://127.0.0.1:8787/v1", "source-changed", "native-key");
        var appearance = await access.CaptureMagpieModelSelectionAsync(selected with { Theme = "dark" }, selected);
        Assert.Equal(selected.MagpieModelSourceFingerprint, appearance.MagpieModelSourceFingerprint);
        using var lease = await access.ResolveAsync(appearance);
        Assert.Equal("source-changed", lease.Endpoint.ModelId);
    }

    [Fact]
    public async Task SwitchingAwayFromMagpieClearsItsSelectionSource()
    {
        await Write("http://127.0.0.1:8787/v1", "source", "native-only");
        using var oauth = new OAuthTokenStore(secrets);
        var access = Coordinator(oauth);
        var selected = await access.CaptureMagpieModelSelectionAsync(new WorkspaceSettings
        { Endpoint = new(ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "selected") });
        Assert.NotNull(selected.MagpieModelSourceFingerprint);
        var other = await access.CaptureMagpieModelSelectionAsync(selected with
        { Endpoint = new(ProviderKind.OpenAiCompatible, "https://api.openai.com/v1", "gpt-model") });
        Assert.Null(other.MagpieModelSourceFingerprint);
    }

    private ProviderAccessCoordinator Coordinator(OAuthTokenStore oauth) => new(secrets, new(ConnectionPath), oauth);
    private Task Write(string baseUrl, string model, string apiKey) => File.WriteAllTextAsync(ConnectionPath, JsonSerializer.Serialize(new { baseUrl, model, apiKey }));
    public void Dispose() => directory.Delete(true);
}
