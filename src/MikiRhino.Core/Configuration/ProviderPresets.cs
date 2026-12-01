using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Security;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Configuration;

public sealed record ProviderPreset(string Id, string Label, string LabelZh, ProviderKind ProviderKind, string DefaultBaseUrl,
    string SuggestedModelId, bool RequiresApiKey, string Category = "global", string? DocsUrl = null,
    string AuthMode = "apiKey", string? Badge = null, string? BadgeZh = null);

public static class ProviderPresets
{
    public static IReadOnlyList<ProviderPreset> All { get; } = Load();

    private static IReadOnlyList<ProviderPreset> Load()
    {
        using var resource = typeof(ProviderPresets).Assembly.GetManifestResourceStream("MikiRhino.ProviderPresets.json")!;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var presets = JsonSerializer.Deserialize<ProviderPreset[]>(resource, options)!;
        foreach (var preset in presets)
        {
            _ = EndpointValidator.ValidateAndNormalize(preset.ProviderKind, preset.DefaultBaseUrl, !preset.RequiresApiKey);
            if (preset.Category is not ("recommended" or "global" or "china" or "local") ||
                preset.AuthMode is not ("apiKey" or "magpie" or "local" or "oauthOrApiKey") ||
                preset.DocsUrl is { Length: > 0 } docs && (!Uri.TryCreate(docs, UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) ||
                    !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)))
                throw I18nCatalog.Error("settings.invalid");
        }
        if (presets.Select(preset => preset.Id).Distinct(StringComparer.Ordinal).Count() != presets.Length)
            throw I18nCatalog.Error("settings.invalid");
        return Array.AsReadOnly(presets);
    }
}
