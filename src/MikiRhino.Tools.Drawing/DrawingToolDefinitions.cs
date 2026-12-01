using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing;

public static class DrawingToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") => Array.AsReadOnly(new[]
    {
        Tool("drawing_create_section_cut", "section", """
            {"name":{"type":"string","minLength":1,"maxLength":100},"plane":{"type":"string","enum":["xy","xz","yz"]},
             "elevationM":{"type":"number","minimum":-1000000,"maximum":1000000},"offsetM":{"type":"number","minimum":-1000000,"maximum":1000000},
             "direction":{"type":"string","enum":["positive","negative"]},
             "widthM":{"type":"number","exclusiveMinimum":0,"maximum":1000000},"heightM":{"type":"number","exclusiveMinimum":0,"maximum":1000000}}
            """, """["name","plane","direction","widthM","heightM"]""", locale),
        Tool("drawing_generate_make2d", "make2d", """
            {"viewName":{"type":"string","minLength":1,"maxLength":100},"namedView":{"type":"string","minLength":1,"maxLength":100},
             "clippingPlaneId":{"type":"string","format":"uuid"},"objectIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":1000,"uniqueItems":true},
             "includeHidden":{"type":"boolean"}}
            """, """["viewName","objectIds"]""", locale),
        Tool("drawing_compose_layout", "layout", """
            {"layoutName":{"type":"string","minLength":1,"maxLength":100},"viewNames":{"type":"array","items":{"type":"string","minLength":1,"maxLength":100},"minItems":1,"maxItems":4,"uniqueItems":true},
             "paperFormat":{"type":"string","enum":["A3","A2","A1","A0","ArchD","Letter"]},"orientation":{"type":"string","enum":["Landscape","Portrait"]},
             "scaleDenominator":{"type":"integer","enum":[20,50,100,200,500]},"title":{"type":"string","minLength":1,"maxLength":100}}
            """, """["layoutName","viewNames","paperFormat","orientation"]""", locale),
        Tool("drawing_export_pdf", "pdf", """
            {"layoutIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":100,"uniqueItems":true},
             "path":{"type":"string","minLength":1,"maxLength":4096},"overwrite":{"type":"boolean"}}
            """, """["layoutIds","path","overwrite"]""", locale, destructive: true)
    });

    private static ToolDescriptor Tool(string name, string key, string properties, string required, string locale, bool destructive = false)
    {
        using var json = JsonDocument.Parse("{\"type\":\"object\",\"properties\":" + properties + ",\"required\":" + required + ",\"additionalProperties\":false}");
        return new(name, DrawingI18n.Text("drawing.tool." + key, locale), json.RootElement.Clone(), ReadOnly: false, Destructive: destructive);
    }
}
