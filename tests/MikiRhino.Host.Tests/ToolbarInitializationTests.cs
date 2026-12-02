using MikiRhino.Core.Configuration;
using MikiRhino.Plugin;

namespace MikiRhino.Host.Tests;

public sealed class ToolbarInitializationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "miki-toolbar-init-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(directory, "settings.json");
    public ToolbarInitializationTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public async Task FirstRunShowsBeforePersistingInitializedFlag()
    {
        var store = new SettingsStore(FilePath);
        var settings = await store.LoadAsync();
        var shown = false;

        var success = await ToolbarInitialization.TryInitializeAsync(store, settings, () =>
        {
            Assert.False(File.Exists(FilePath));
            shown = true;
            return true;
        });

        Assert.True(success);
        Assert.True(shown);
        Assert.True((await store.LoadAsync()).ToolbarInitialized);
    }

    [Fact]
    public async Task LaterLaunchLeavesUserClosedToolbarAlone()
    {
        var store = new SettingsStore(FilePath);
        await store.MarkToolbarInitializedAsync();
        var settings = await store.LoadAsync();
        var before = await File.ReadAllTextAsync(FilePath);
        var showCalls = 0;

        var success = await ToolbarInitialization.TryInitializeAsync(store, settings, () => { showCalls++; return true; });

        Assert.True(success);
        Assert.Equal(0, showCalls);
        Assert.Equal(before, await File.ReadAllTextAsync(FilePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeFailureDoesNotMarkInitializedAndAllowsRetry(bool throws)
    {
        var store = new SettingsStore(FilePath);
        var settings = await store.LoadAsync();
        var showCalls = 0;
        var success = await ToolbarInitialization.TryInitializeAsync(store, settings, () =>
        {
            showCalls++;
            if (throws) throw new InvalidOperationException("Native toolbar unavailable.");
            return false;
        });

        Assert.False(success);
        Assert.Equal(1, showCalls);
        Assert.False((await store.LoadAsync()).ToolbarInitialized);
        Assert.False(File.Exists(FilePath));
        Assert.True(await ToolbarInitialization.TryInitializeAsync(store, settings, () => true));
        Assert.True((await store.LoadAsync()).ToolbarInitialized);
    }

    [Fact]
    public async Task SettingsFailureIsContainedAndCanBeRetriedAfterRepair()
    {
        var store = new SettingsStore(FilePath);
        var settings = await store.LoadAsync();
        Directory.CreateDirectory(FilePath);
        var shown = false;

        var success = await ToolbarInitialization.TryInitializeAsync(store, settings, () => shown = true);

        Assert.False(success);
        Assert.True(shown);
        Assert.True(Directory.Exists(FilePath));
        Directory.Delete(FilePath);
        Assert.True(await ToolbarInitialization.TryInitializeAsync(store, settings, () => true));
        Assert.True((await store.LoadAsync()).ToolbarInitialized);
    }

    [Fact]
    public async Task FirstRunPreservesSettingsChangedAfterStartupRead()
    {
        var toolbarStore = new SettingsStore(FilePath);
        var startupSettings = await toolbarStore.LoadAsync();
        await new SettingsStore(FilePath).SaveAsync(startupSettings with { Theme = "dark", Locale = "zh-CN" });

        Assert.True(await ToolbarInitialization.TryInitializeAsync(toolbarStore, startupSettings, () => true));

        var saved = await toolbarStore.LoadAsync();
        Assert.True(saved.ToolbarInitialized);
        Assert.Equal("dark", saved.Theme);
        Assert.Equal("zh-CN", saved.Locale);
    }
}
