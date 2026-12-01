using System.Text.Json;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

/// <summary>Canonical schemas shared by the Rhino tool registry and platform-independent contract tests.</summary>
public static class InProcessToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> All { get; } = Create();
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale) => Create(locale);

    private static IReadOnlyList<ToolDescriptor> Create(string locale = "en") => Array.AsReadOnly(new[]
    {
        Tool(locale, "get_scene_summary", "scene", "{}", "[]"),
        Tool(locale, "list_layers", "layers", "{}", "[]"),
        Tool(locale, "list_objects", "objects", "{}", "[]"),
        Tool(locale, "get_selected_objects", "selected", "{}", "[]"),
        Tool(locale, "inspect_geometry", "inspect", """{"objectId":{"type":"string","format":"uuid"}}""", """["objectId"]"""),
        Tool(locale, "select_objects", "select", ObjectIds, """["objectIds"]"""),
        Tool(locale, "highlight_objects", "highlight", ObjectIds, """["objectIds"]"""),
        Tool(locale, "capture_viewport", "capture", """{"width":{"type":"integer","minimum":64,"maximum":4096},"height":{"type":"integer","minimum":64,"maximum":4096}}""", "[]"),
        Tool(locale, "run_python_script", "python", """{"code":{"type":"string","minLength":1,"maxLength":262144}}""", """["code"]""", false, true)
    });

    private const string ObjectIds = """{"objectIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":1000,"uniqueItems":true}}""";
    private static ToolDescriptor Tool(string locale, string name, string key, string properties, string required, bool readOnly = true, bool destructive = false)
    {
        using var document = JsonDocument.Parse("{\"type\":\"object\",\"properties\":" + properties + ",\"required\":" + required + ",\"additionalProperties\":false}");
        return new(name, HostI18n.Text("host.tool." + key, locale), document.RootElement.Clone(), readOnly, destructive);
    }
}
