using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing;

public static class DrawingToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en")
    {
        var tools = new List<ToolDescriptor>
        {
            Tool("drawing_create_section_cut", "section", """
                {"name":{"type":"string","minLength":1,"maxLength":100},"plane":{"type":"string","enum":["xy","xz","yz"]},
                 "scaleDenominator":{"type":"integer","enum":[20,50,100,200,500]},"includePoche":{"type":"boolean"},"pochePattern":{"type":"string","enum":["Solid","ANSI31","DiagonalCross"]},
                 "objectIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":256,"uniqueItems":true},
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
                 "titleblockPreset":{"type":"string","enum":["None","A3","A1","ArchD"]},"projectName":{"type":"string","maxLength":80},
                 "sheetNumber":{"type":"string","maxLength":32},"drawingTitle":{"type":"string","maxLength":80},
                 "date":{"type":"string","maxLength":32},"revision":{"type":"string","maxLength":24},
                 "scaleDenominator":{"type":"integer","enum":[20,50,100,200,500]},"title":{"type":"string","minLength":1,"maxLength":100}}
                """, """["layoutName","viewNames","paperFormat","orientation"]""", locale),
            Tool("drawing_add_dimensions", "dimensions", """
                {"viewName":{"type":"string","minLength":1,"maxLength":100},"edge":{"type":"string","enum":["Top","Bottom","Left","Right"]},
                 "coordinatesM":{"type":"array","items":{"type":"number"},"minItems":2,"maxItems":128},"scaleDenominator":{"type":"integer","enum":[20,50,100,200,500]},
                 "levelsM":{"type":"array","items":{"type":"number"},"maxItems":64},"datumHeightM":{"type":"number"},"datumLabel":{"type":"string","maxLength":64}}
                """, """["viewName","edge","coordinatesM","scaleDenominator"]""", locale, destructive: true),
            Tool("drawing_export_pdf", "pdf", """
                {"layoutIds":{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":100,"uniqueItems":true},
                 "path":{"type":"string","minLength":1,"maxLength":4096},"overwrite":{"type":"boolean"}}
                """, """["layoutIds","path","overwrite"]""", locale, destructive: true)
        };
        tools.Add(tools.Single(t => t.Name == "drawing_create_section_cut") with { Name = "drawing_create_section" });
        tools.Add(tools.Single(t => t.Name == "drawing_compose_layout") with { Name = "drawing_create_layout" });
        return tools.AsReadOnly();
    }

    private static ToolDescriptor Tool(string name, string key, string properties, string required, string locale, bool destructive = false)
    {
        using var json = JsonDocument.Parse("{\"type\":\"object\",\"properties\":" + properties + ",\"required\":" + required + ",\"additionalProperties\":false}");
        return new(name, DrawingI18n.Text("drawing.tool." + key, locale), json.RootElement.Clone(), ReadOnly: false, Destructive: destructive);
    }
}
