using System.Text.Json;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Sync;

/// <summary>Host-owned descriptors for the pure Sync pack, independent of RhinoCommon and provider transports.</summary>
public static class SyncToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> All { get; } = ForLocale("en");
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale) => Array.AsReadOnly(new[]
    {
        Tool(locale, "sync_audit_scene", "syncAudit", "{}", "[]"),
        Tool(locale, "sync_plan_cleanup", "syncPlan", """{"rulePreset":{"type":"string","enum":["clean","aia","iso13567"],"maxLength":8}}""", "[]"),
        Tool(locale, "sync_apply_cleanup", "syncApply", """{"planHash":{"type":"string","minLength":64,"maxLength":64}}""", """["planHash"]""", false, true),
        Tool(locale, "sync_compute_gfa", "syncGfa", "{" + MetricScope + """, "levelBandHeightM":{"type":"number","minimum":0.001,"maximum":10000},"originElevationM":{"type":"number","minimum":-10000000,"maximum":10000000}}""", "[]"),
        Tool(locale, "sync_compute_wwr", "syncWwr", "{" + MetricScope + """, "wallLayerPattern":{"type":"string","maxLength":1024},"glazingLayerPattern":{"type":"string","maxLength":1024},"maxWwrThreshold":{"type":"number","minimum":0,"maximum":1},"wallAreaIncludesGlazing":{"type":"boolean"},"highlightViolations":{"type":"boolean"}}""", "[]")
    });

    private const string MetricScope = """
        "layerPattern":{"type":"string","maxLength":1024},"objectIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":1000,"uniqueItems":true}
        """;
    private static ToolDescriptor Tool(string locale, string name, string key, string properties, string required, bool readOnly = true, bool destructive = false)
    {
        using var document = JsonDocument.Parse("{\"type\":\"object\",\"properties\":" + properties + ",\"required\":" + required + ",\"additionalProperties\":false}");
        return new(name, SyncMessages.Text("sync.tool." + key, locale), document.RootElement.Clone(), readOnly, destructive);
    }
}
