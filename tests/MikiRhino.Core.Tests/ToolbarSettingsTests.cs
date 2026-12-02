using System.Text.Json;
using MikiRhino.Core.Configuration;

namespace MikiRhino.Core.Tests;

public sealed class ToolbarSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "miki-toolbar-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(directory, "settings.json");
    private string LockPath => Path.Combine(directory, ".locks", "settings.json.lock");
    public ToolbarSettingsTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public async Task InitializedFlagRoundTripsWithExistingSettings()
    {
        await File.WriteAllTextAsync(FilePath, """{"ToolbarInitialized":true,"Locale":"zh-CN","Theme":"dark"}""");
        var store = new SettingsStore(FilePath);
        WorkspaceSettings? settings = null;
        var error = await Record.ExceptionAsync(async () => settings = await store.LoadAsync());

        Assert.Null(error);
        Assert.NotNull(settings);
        await store.SaveAsync(settings);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        Assert.True(json.RootElement.GetProperty("ToolbarInitialized").GetBoolean());
        Assert.Equal("zh-CN", json.RootElement.GetProperty("Locale").GetString());
        Assert.Equal("dark", json.RootElement.GetProperty("Theme").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Locale\":\"zh-CN\",\"Theme\":\"dark\"}")]
    public async Task LegacySettingsDefaultToUninitialized(string json)
    {
        await File.WriteAllTextAsync(FilePath, json);
        var settings = await new SettingsStore(FilePath).LoadAsync();
        Assert.False(settings.ToolbarInitialized);
    }

    [Fact]
    public async Task MissingFileDefaultsToUninitializedWithoutWriting()
    {
        var settings = await new SettingsStore(FilePath).LoadAsync();
        Assert.False(settings.ToolbarInitialized);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task StalePanelSavePreservesInitializedFlagAndAppliesUserChanges()
    {
        var panelStore = new SettingsStore(FilePath);
        var stale = await panelStore.LoadAsync();
        await new SettingsStore(FilePath).SaveAsync(stale with { ToolbarInitialized = true });

        await panelStore.SaveAsync(stale with { Locale = "zh-CN", Theme = "dark", DisabledSkillIds = ["terrain"] });

        var saved = await panelStore.LoadAsync();
        Assert.True(saved.ToolbarInitialized);
        Assert.Equal("zh-CN", saved.Locale);
        Assert.Equal("dark", saved.Theme);
        Assert.Equal(new[] { "terrain" }, saved.DisabledSkillIds);
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task MarkInitializedPreservesLatestSavedSettings()
    {
        var toolbarStore = new SettingsStore(FilePath);
        var panelStore = new SettingsStore(FilePath);
        await panelStore.SaveAsync(new WorkspaceSettings { Locale = "zh-CN", Theme = "dark", AutoStartMcpBridge = true });

        await toolbarStore.MarkToolbarInitializedAsync();

        var saved = await panelStore.LoadAsync();
        Assert.True(saved.ToolbarInitialized);
        Assert.Equal("zh-CN", saved.Locale);
        Assert.Equal("dark", saved.Theme);
        Assert.True(saved.AutoStartMcpBridge);
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentInitializationAndPanelSaveRetainBothChanges(bool markFirst)
    {
        var toolbarStore = new SettingsStore(FilePath);
        var panelStore = new SettingsStore(FilePath);
        var stale = await panelStore.LoadAsync();
        var next = stale with { Locale = "zh-CN", Theme = "dark", DisabledSkillIds = ["terrain"] };
        await Task.WhenAll(markFirst
            ? [toolbarStore.MarkToolbarInitializedAsync(), panelStore.SaveAsync(next)]
            : [panelStore.SaveAsync(next), toolbarStore.MarkToolbarInitializedAsync()]);

        var saved = await panelStore.LoadAsync();
        Assert.True(saved.ToolbarInitialized);
        Assert.Equal("zh-CN", saved.Locale);
        Assert.Equal("dark", saved.Theme);
        Assert.Equal(new[] { "terrain" }, saved.DisabledSkillIds);
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalWriterLockHonorsCancellationWithoutChangingSettings(bool markInitialized)
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings { Theme = "light" });
        var before = await File.ReadAllTextAsync(FilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
        using var held = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => markInitialized
            ? store.MarkToolbarInitializedAsync(cancellation.Token)
            : store.SaveAsync(new WorkspaceSettings { Theme = "dark" }, cancellation.Token));

        Assert.Equal(before, await File.ReadAllTextAsync(FilePath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalWriterLockDefersReadingUntilTheOtherWriterFinishes(bool markInitialized)
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings());
        Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
        using var held = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var waiting = markInitialized ? store.MarkToolbarInitializedAsync()
            : store.SaveAsync(new WorkspaceSettings { Theme = "dark" });
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(() => waiting.WaitAsync(TimeSpan.FromMilliseconds(150)));
            // Simulate the settings replacement performed by the current lock owner.
            await File.WriteAllTextAsync(FilePath, """{"ToolbarInitialized":true,"Locale":"zh-CN","Theme":"light"}""");
        }
        finally { held.Dispose(); await waiting; }

        var saved = await store.LoadAsync();
        Assert.True(saved.ToolbarInitialized);
        Assert.Equal(markInitialized ? "zh-CN" : "en", saved.Locale);
        Assert.Equal(markInitialized ? "light" : "dark", saved.Theme);
        Assert.True(File.Exists(LockPath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task BusyExternalWriterEventuallyReportsWriteFailureWithoutReplacingSettings()
    {
        var store = new SettingsStore(FilePath);
        await store.SaveAsync(new WorkspaceSettings { Theme = "light" });
        var before = await File.ReadAllTextAsync(FilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
        using var held = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.MarkToolbarInitializedAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("settings.writeFailed", error.Data["i18nKey"]);
        Assert.Equal(before, await File.ReadAllTextAsync(FilePath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task InvalidLockDirectoryReportsWriteFailureWithoutReplacingSettings()
    {
        await File.WriteAllTextAsync(FilePath, "{}");
        await File.WriteAllTextAsync(Path.Combine(directory, ".locks"), "not a directory");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SettingsStore(FilePath).SaveAsync(new WorkspaceSettings { Theme = "dark" }));

        Assert.Equal("settings.writeFailed", error.Data["i18nKey"]);
        Assert.Equal("{}", await File.ReadAllTextAsync(FilePath));
    }
}
