using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Ifc.Localization;

namespace MikiRhino.Tools.Ifc;

public static class IfcToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en")
    {
        using var schema = JsonDocument.Parse("""
            {"type":"object","properties":{"path":{"type":"string","minLength":1,"maxLength":4096},"overwrite":{"type":"boolean"}},"required":["path"],"additionalProperties":false}
            """);
        return [new("openbim_export_ifc", IfcI18n.Text("ifc.exportTool", locale), schema.RootElement.Clone(), ReadOnly: true, Destructive: true)];
    }
}
