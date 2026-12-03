using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "miki-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(directory, "settings.json");
    public SettingsStoreTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public async Task RoundTripsNonSecretSettingsAndAtomicallyReplacesExistingFile()
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings());
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync("work", "api-key-sentinel");
        var settings = new WorkspaceSettings
        {
            Endpoint = new(ProviderKind.MagpieGateway, "http://localhost:8080", "model-one", "work", true,
                new Dictionary<string, string> { ["OpenAI-Project"] = "project-one" }),
            Locale = "zh-CN", Theme = "dark", Yolo = true, DisabledSkillIds = ["terrain", "panelize"]
        };
        await store.SaveAsync(settings);
        var copy = await store.LoadAsync();
        Assert.Equal(ProviderKind.MagpieGateway, copy.Endpoint.Kind);
        Assert.Equal("http://localhost:8080/v1", copy.Endpoint.BaseUrl);
        Assert.Equal("model-one", copy.Endpoint.ModelId);
        Assert.Equal("work", copy.Endpoint.ProfileId);
        Assert.True(copy.Endpoint.AllowMissingKeyForLoopback);
        Assert.Equal("project-one", copy.Endpoint.Headers["OpenAI-Project"]);
        Assert.Equal("zh-CN", copy.Locale);
        Assert.Equal("dark", copy.Theme);
        Assert.True(copy.Yolo);
        Assert.Equal(new[] { "panelize", "terrain" }, copy.DisabledSkillIds);
        var json = await File.ReadAllTextAsync(FilePath);
        Assert.DoesNotContain("api-key-sentinel", json);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(new[] { "Endpoint", "AutoStartMcpBridge", "ShowDeveloperDetails", "ArchitecturalMode", "Locale", "Theme", "Yolo", "DisabledSkillIds" }, document.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "Kind", "BaseUrl", "ModelId", "ProfileId", "AllowMissingKeyForLoopback", "Headers" },
            document.RootElement.GetProperty("Endpoint").EnumerateObject().Select(p => p.Name));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task MissingFileReturnsDefaults()
    {
        var settings = await new SettingsStore(FilePath).LoadAsync();
        Assert.Equal("en", settings.Locale);
        Assert.Equal("system", settings.Theme);
        Assert.True(settings.Yolo);
        Assert.Empty(settings.DisabledSkillIds);
        Assert.Equal("https://api.openai.com/v1", settings.Endpoint.BaseUrl);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task YoloDefaultsWhenAbsentAndExplicitFalseSurvivesSave()
    {
        var store = new SettingsStore(FilePath);
        await File.WriteAllTextAsync(FilePath, "{}");
        Assert.True((await store.LoadAsync()).Yolo);
        await store.SaveAsync(new WorkspaceSettings { Yolo = false });
        Assert.False((await store.LoadAsync()).Yolo);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        Assert.False(json.RootElement.GetProperty("Yolo").GetBoolean());
    }

    [Fact]
    public async Task DeveloperDetailsAreOffAndArchitectureChoiceSurvivesRoundTrip()
    {
        var store = new SettingsStore(FilePath);
        var settings = await store.LoadAsync();
        Assert.False(settings.ShowDeveloperDetails);
        Assert.True(settings.ArchitecturalMode);
        await store.SaveAsync(settings with { ShowDeveloperDetails = true, ArchitecturalMode = false });
        var loaded = await store.LoadAsync();
        Assert.True(loaded.ShowDeveloperDetails);
        Assert.False(loaded.ArchitecturalMode);
    }

    [Theory]
    [InlineData("zh-HK", "zh-CN")]
    [InlineData("en-GB", "en")]
    public async Task InitialLocaleFollowsSystemAndSavedChoiceRemainsAuthoritative(string system, string expected)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(system);
            var store = new SettingsStore(FilePath);
            Assert.Equal(expected, (await store.LoadAsync()).Locale);
            await store.SaveAsync(new WorkspaceSettings { Locale = "en" });
            Assert.Equal("en", (await store.LoadAsync()).Locale);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public async Task NewInstallStartsBridgeAndPreservesExplicitFalseAcrossSaves()
    {
        var store = new SettingsStore(FilePath);
        Assert.True((await store.LoadAsync()).AutoStartMcpBridge);
        await File.WriteAllTextAsync(FilePath, "{\"AutoStartMcpBridge\":false}");
        var disabled = await store.LoadAsync();
        Assert.False(disabled.AutoStartMcpBridge);
        await store.SaveAsync(disabled with { Theme = "dark" });
        Assert.False((await store.LoadAsync()).AutoStartMcpBridge);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        Assert.False(json.RootElement.GetProperty("AutoStartMcpBridge").GetBoolean());
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("{\"Endpoint\":null}")]
    [InlineData("{\"ApiKey\":\"api-key-sentinel\"}")]
    [InlineData("{\"MagpieModelSourceFingerprint\":\"api-key-sentinel\"}")]
    [InlineData("{\"Endpoint\":{\"Kind\":0,\"BaseUrl\":\"https://example.com?key=api-key-sentinel\"}}")]
    [InlineData("{\"Endpoint\":{\"Kind\":0,\"BaseUrl\":\"https://example.com\",\"Headers\":{\"Authorization\":\"api-key-sentinel\"}}}")]
    public async Task RejectsMalformedOrCredentialBearingSettingsWithoutLeakingContent(string json)
    {
        await File.WriteAllTextAsync(FilePath, json);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new SettingsStore(FilePath).LoadAsync());
        Assert.Equal("settings.invalid", error.Data["i18nKey"]);
        Assert.DoesNotContain("api-key-sentinel", error.ToString());
        Assert.Equal(json, await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task PreCancelledSavePreservesExistingSettingsAndLeavesNoTemporaryFile()
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings());
        var before = await File.ReadAllTextAsync(FilePath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(new WorkspaceSettings { Yolo = true }, cancellation.Token));
        Assert.Equal(before, await File.ReadAllTextAsync(FilePath));
        Assert.Single(Directory.GetFiles(directory));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.LoadAsync(cancellation.Token));
    }

    [Fact]
    public async Task CancelledTemporaryWritePreservesOriginalAndCleansTemporaryFile()
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings());
        var before = await File.ReadAllTextAsync(FilePath);
        using var cancellation = new CancellationTokenSource();
        using var watcher = new FileSystemWatcher(directory, "*.tmp");
        watcher.Created += (_, _) => cancellation.Cancel();
        watcher.EnableRaisingEvents = true;
        var large = new WorkspaceSettings { Endpoint = new(ProviderKind.OpenAiCompatible,
            "https://example.com", new string('m', 16 * 1024 * 1024)) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(large, cancellation.Token));
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal(before, await File.ReadAllTextAsync(FilePath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task FailedReplacementCleansTemporaryFileAndReportsLocalizedError()
    {
        Directory.CreateDirectory(FilePath);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SettingsStore(FilePath).SaveAsync(new WorkspaceSettings()));
        Assert.Equal("settings.writeFailed", error.Data["i18nKey"]);
        Assert.True(Directory.Exists(FilePath));
        Assert.Empty(Directory.GetFiles(directory));
    }
}
