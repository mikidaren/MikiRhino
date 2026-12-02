using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class MinimalPreferencesBridgeTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void PreferencesRoundTripInSaveAndHydrationWithoutSecrets(bool developer, bool architecture)
    {
        var fields = $"\"showDeveloperDetails\":{developer.ToString().ToLowerInvariant()},\"architecturalMode\":{architecture.ToString().ToLowerInvariant()}";
        var save = "{\"kind\":\"request\",\"id\":\"save\",\"type\":\"saveSettings\",\"payload\":{\"providerKind\":\"OpenAiCompatible\",\"baseUrl\":\"https://api.openai.com\",\"modelId\":\"model\",\"locale\":\"en\"," + fields + "}}";
        var request = UiBridgeCodec.ParseRequest(save).Request;
        Assert.Contains(fields, UiBridgeCodec.SerializeRequest("save", request));

        var hydrated = "{\"kind\":\"event\",\"id\":\"ready\",\"type\":\"hydrated\",\"payload\":{\"locale\":\"en\",\"settingsSummary\":{\"hasApiKey\":false,\"providerKind\":\"OpenAiCompatible\",\"baseUrl\":\"https://api.openai.com\",\"modelId\":\"model\"," + fields + "},\"models\":[],\"skills\":[],\"yolo\":false,\"documentName\":\"Studio.3dm\",\"units\":\"Meters\",\"canUndoLastTurn\":false,\"documentId\":\"1\"}}";
        var result = UiBridgeCodec.SerializeEvent("ready", UiBridgeCodec.ParseEvent(hydrated).Event);
        Assert.Contains(fields, result);
        Assert.DoesNotContain("\"apiKey\"", result);
        Assert.DoesNotContain("bearer", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("{}")]
    public void PreferencesRejectNonBooleanValues(string invalid)
    {
        var original = UiBridgeCodec.SerializeRequest("save", new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en"));
        var hydration = UiBridgeCodec.SerializeEvent("ready", new HydratedEvent("en",
            new SettingsSummary(false, "OpenAiCompatible", "https://api.openai.com", "model"), [], [], false, "Studio.3dm", "Meters"));
        foreach (var field in new[] { "showDeveloperDetails", "architecturalMode" })
        {
            var json = original.Replace("\"locale\":\"en\"", "\"locale\":\"en\",\"" + field + "\":" + invalid, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
            var invalidSummary = hydration.Replace("\"modelId\":\"model\"", "\"modelId\":\"model\",\"" + field + "\":" + invalid, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(invalidSummary));
        }
    }

    [Fact]
    public void LegacySaveWithoutPreferencesRemainsValid()
    {
        var legacy = new SaveSettingsRequest("OpenAiCompatible", "https://api.openai.com", "model", "en");
        Assert.Equal(legacy, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("save", legacy)).Request);
    }
}
