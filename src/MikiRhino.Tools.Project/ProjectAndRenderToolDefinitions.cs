using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Localization;

namespace MikiRhino.Tools.Project;

public static class ProjectAndRenderToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en")
    {
        ToolDescriptor Tool(string name, string properties, string required, bool readOnly = false, bool destructive = false)
        {
            using var schema = JsonDocument.Parse("{\"type\":\"object\",\"additionalProperties\":false,\"properties\":" + properties + ",\"required\":" + required + "}");
            return new(name, ProjectRenderI18n.Text(name, locale), schema.RootElement.Clone(), readOnly, destructive);
        }
        return [
            Tool("project_link_files", """
                {"action":{"type":"string","enum":["add","remove"]},"id":{"type":"string","maxLength":100},"relativePath":{"type":"string","maxLength":2048},
                 "kind":{"type":"string","enum":["Model3dm","ReferenceImage"]},"roleNote":{"type":"string","maxLength":1024}}
                """, """["action","id"]""", destructive: true),
            Tool("project_query_linked_files", """
                {"maxEntries":{"type":"integer","minimum":1,"maximum":64},"maxBytes":{"type":"integer","minimum":64,"maximum":65536}}
                """, "[]", readOnly: true),
            Tool("render_apply_viewport_style", """
                {"style":{"type":"string","enum":["clay","arctic","diagram-pen","shaded","rendered"]},"camera":{"type":"string","enum":["iso-ne","iso-sw","eye-level","top-plan","elevation-n","elevation-s","elevation-e","elevation-w"]}}
                """, "[]"),
            Tool("render_capture_views", """
                {"outputDirectory":{"type":"string","maxLength":2048},"filePrefix":{"type":"string","maxLength":100},
                 "width":{"type":"integer","minimum":64,"maximum":4096},"height":{"type":"integer","minimum":64,"maximum":4096},"overwrite":{"type":"boolean"},
                 "views":{"type":"array","minItems":1,"maxItems":32,"uniqueItems":true,"items":{"type":"string","maxLength":100}}}
                """, """["outputDirectory","filePrefix","views"]""", destructive: true)
        ];
    }
}
