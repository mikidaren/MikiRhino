using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Site.Localization;

namespace MikiRhino.Tools.Site;

public static class SiteToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") =>
    [
        new("site_fetch_osm", SiteI18n.Text("site.fetch.description", locale), Schema("""
            {"type":"object","properties":{"latitude":{"type":"number","minimum":-90,"maximum":90},"longitude":{"type":"number","minimum":-180,"maximum":180},"radiusM":{"type":"number","minimum":10,"maximum":2500},"endpointUrl":{"type":"string","maxLength":2048},"localFilePath":{"type":"string","minLength":1,"maxLength":4096},"createRoadSurfaces":{"type":"boolean","default":true},"roadSurfaceElevationM":{"type":"number","minimum":-1,"maximum":2,"default":0.02}},"additionalProperties":false}
            """), ReadOnly: false, Destructive: true),
        new("site_analyze_context", SiteI18n.Text("site.analyze.description", locale), Schema("""
            {"type":"object","properties":{"sitePolygonM":{"type":"array","minItems":3,"maxItems":2049,"items":{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"}},"required":["x","y"],"additionalProperties":false}},"frontSetbackM":{"type":"number","minimum":0},"sideSetbackM":{"type":"number","minimum":0},"rearSetbackM":{"type":"number","minimum":0},"preview":{"type":"boolean","default":true}},"additionalProperties":false}
            """), ReadOnly: true)
    ];

    private static JsonElement Schema(string json) => JsonSerializer.Deserialize<JsonElement>(json);
}
