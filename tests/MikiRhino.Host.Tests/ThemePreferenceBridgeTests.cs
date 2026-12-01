using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class ThemePreferenceBridgeTests
{
    private static HydratedEvent Hydrated(string? theme = null) => new("en",
        new SettingsSummary(false, "OpenAiCompatible", "https://api.openai.com", "model"),
        [], [], false, "Studio.3dm", "Meters", Theme: theme);

    [Theory]
    [InlineData("system")]
    [InlineData("light")]
    [InlineData("dark")]
    public void ThemeRoundTripsAcrossAllThreeBridgeContracts(string theme)
    {
        var save = new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en", Theme: theme);
        Assert.Equal(save, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("save", save)).Request);
        var quick = new SetThemePreferenceRequest(theme);
        Assert.Equal(quick, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("quick", quick)).Request);
        var hydrated = Assert.IsType<HydratedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("ready", Hydrated(theme))).Event);
        Assert.Equal(theme, hydrated.Theme);
    }

    [Fact]
    public void LegacyMessagesOmitThemeAndStillParse()
    {
        var save = UiBridgeCodec.SerializeRequest("save", new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en"));
        var hydrated = UiBridgeCodec.SerializeEvent("ready", Hydrated());
        Assert.DoesNotContain("\"theme\"", save);
        Assert.DoesNotContain("\"theme\"", hydrated);
        Assert.Null(Assert.IsType<SaveSettingsRequest>(UiBridgeCodec.ParseRequest(save).Request).Theme);
        Assert.Null(Assert.IsType<HydratedEvent>(UiBridgeCodec.ParseEvent(hydrated).Event).Theme);
    }

    [Theory]
    [InlineData("\"neon\"")]
    [InlineData("\"Dark\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("1")]
    [InlineData("{}")]
    public void PresentInvalidThemesAreRejectedInEveryEnvelope(string invalid)
    {
        var save = UiBridgeCodec.SerializeRequest("save", new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en", Theme: "system"));
        var quick = UiBridgeCodec.SerializeRequest("quick", new SetThemePreferenceRequest("system"));
        var hydrated = UiBridgeCodec.SerializeEvent("ready", Hydrated("system"));
        string Replace(string json) => json.Replace("\"theme\":\"system\"", "\"theme\":" + invalid, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(Replace(save)));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(Replace(quick)));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(Replace(hydrated)));
    }

    [Fact]
    public void QuickSwitchRequiresThemeAndSerializationValidatesIt()
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest("""{"kind":"request","id":"q","type":"setThemePreference","payload":{}}"""));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("q", new SetThemePreferenceRequest("neon")));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("h", Hydrated("neon")));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("s", new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en", Theme: "neon")));
    }

    [Theory]
    [InlineData("system")]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task SettingsStorePreservesThemeAlongsideExistingPreferences(string theme)
    {
        var directory = Path.Combine(Path.GetTempPath(), "miki-theme-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(directory, "settings.json"));
            Assert.Equal("system", (await store.LoadAsync()).Theme);
            var original = new WorkspaceSettings { Theme = theme, Locale = "zh-CN", Yolo = true };
            await store.SaveAsync(original);
            Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(await store.LoadAsync()));
            Assert.Equal(theme, JsonSerializer.Deserialize<WorkspaceSettings>(JsonSerializer.Serialize(original))!.Theme);
            Assert.Single(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Theme\":\"neon\"}")]
    [InlineData("{\"Theme\":\"DARK\"}")]
    [InlineData("{\"Theme\":null}")]
    public void MissingAndUnknownLegacySettingsNormalizeToSystem(string json)
    {
        var settings = JsonSerializer.Deserialize<WorkspaceSettings>(json)!;
        Assert.Equal("system", settings.Theme);
        Assert.Contains("\"Theme\":\"system\"", JsonSerializer.Serialize(settings));
    }
}
