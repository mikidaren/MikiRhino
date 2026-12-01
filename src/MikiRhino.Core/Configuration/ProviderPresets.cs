using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Configuration;

public sealed record ProviderPreset(string Id, string Label, string LabelZh, ProviderKind ProviderKind, string DefaultBaseUrl,
    string SuggestedModelId, bool RequiresApiKey);

public static class ProviderPresets
{
    public static IReadOnlyList<ProviderPreset> All { get; } = Load();

    private static IReadOnlyList<ProviderPreset> Load()
    {
        using var resource = typeof(ProviderPresets).Assembly.GetManifestResourceStream("MikiRhino.ProviderPresets.json")!;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var presets = JsonSerializer.Deserialize<ProviderPreset[]>(resource, options)!;
        foreach (var preset in presets)
            _ = EndpointValidator.ValidateAndNormalize(preset.ProviderKind, preset.DefaultBaseUrl, !preset.RequiresApiKey);
        return Array.AsReadOnly(presets);
    }
}
