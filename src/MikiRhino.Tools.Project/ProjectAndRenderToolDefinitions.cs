using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Localization;

namespace MikiRhino.Tools.Project;

public static class ProjectAndRenderToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en")
    {
        ToolDescriptor Tool(string name, string properties, string required, bool readOnly = false, bool destructive = false, string extra = "")
        {
            using var schema = JsonDocument.Parse("{\"type\":\"object\",\"additionalProperties\":false,\"properties\":" + properties + ",\"required\":" + required + extra + "}");
            return new(name, ProjectRenderI18n.Text(name, locale), schema.RootElement.Clone(), readOnly, destructive);
        }
        return [
            // Local versioned metadata writes use ordinary approval: automatic in YOLO, interactive otherwise.
            Tool("project_brain_initialize", """
                {"documents":{"type":"array","maxItems":63,"uniqueItems":true,"items":{"type":"string","maxLength":2048}}}
                """, "[]", readOnly: false, destructive: false),
            Tool("project_brain_add_documents", """
                {"projectId":{"type":"string","format":"uuid"},"expectedRevision":{"type":"integer","minimum":1},
                 "documents":{"type":"array","minItems":1,"maxItems":64,"uniqueItems":true,"items":{"type":"string","maxLength":2048}}}
                """, """["projectId","expectedRevision","documents"]""", readOnly: false, destructive: false),
            Tool("project_brain_record", """
                {"projectId":{"type":"string","format":"uuid"},"expectedRevision":{"type":"integer","minimum":1},
                 "key":{"type":"string","maxLength":64},"kind":{"type":"string","enum":["UserRequirement","AiAssumption","ConfirmedDecision"]},
                 "label":{"type":"string","maxLength":100},"value":{"type":"string","maxLength":180},
                 "unit":{"type":"string","minLength":0,"maxLength":24},"source":{"type":"string","maxLength":100},
                 "scope":{"type":"string","enum":["project","document"]},
                 "supersedes":{"type":"array","maxItems":64,"uniqueItems":true,"items":{"type":"string","format":"uuid"}},
                 "constraint":{"type":"object","additionalProperties":false,"required":["metric","op","threshold"],"properties":{
                    "metric":{"type":"string","enum":["max_height_m","floor_height_m","floor_count","max_far","max_coverage_ratio","min_clearance_m","custom"]},
                    "op":{"type":"string","enum":["<=",">=","==","<",">"]},"threshold":{"type":"number"}}}}
                """, """["projectId","expectedRevision","key","kind","label","value","source","scope"]""", readOnly: false, destructive: false),
            Tool("project_brain_query", """
                {"query":{"type":"string","minLength":0,"maxLength":256},"maxEntries":{"type":"integer","minimum":1,"maximum":64},
                 "maxBytes":{"type":"integer","minimum":256,"maximum":32768}}
                """, "[]", readOnly: true),
            Tool("project_brain_verify", """
                {"metrics":{"type":"object","maxProperties":64,"additionalProperties":{"type":"number"}},
                 "objectIds":{"type":"array","minItems":1,"maxItems":500,"uniqueItems":true,"items":{"type":"string","format":"uuid"}}}
                """, "[]", readOnly: true),
            Tool("project_link_files", """
                {"action":{"type":"string","enum":["add","remove"]},"id":{"type":"string","maxLength":100},"relativePath":{"type":"string","maxLength":2048},
                 "kind":{"type":"string","enum":["Model3dm","ReferenceImage"]},"roleNote":{"type":"string","maxLength":1024}}
                """, """["action","id"]""", destructive: true),
            Tool("project_query_linked_files", """
                {"maxEntries":{"type":"integer","minimum":1,"maximum":64},"maxBytes":{"type":"integer","minimum":64,"maximum":65536}}
                """, "[]", readOnly: true),
            Tool("render_apply_viewport_style", """
                {"style":{"type":"string","enum":["clay","arctic","diagram-pen","shaded","rendered"]},"camera":{"type":"string","enum":["iso-ne","iso-sw","eye-level","top-plan","elevation-n","elevation-s","elevation-e","elevation-w"]},
                 "location":{"type":"object","additionalProperties":false,"required":["x","y","z"],"properties":{"x":{"type":"number"},"y":{"type":"number"},"z":{"type":"number"}}},
                 "target":{"type":"object","additionalProperties":false,"required":["x","y","z"],"properties":{"x":{"type":"number"},"y":{"type":"number"},"z":{"type":"number"}}},
                 "lensMm":{"type":"number","minimum":10,"maximum":200},"saveNamedView":{"type":"string","minLength":1,"maxLength":100}}
                """, "[]"),
            Tool("render_assign_pbr_material", """
                {"layerNames":{"type":"array","minItems":1,"maxItems":64,"uniqueItems":true,"items":{"type":"string","minLength":1,"maxLength":256}},
                 "objectIds":{"type":"array","minItems":1,"maxItems":500,"uniqueItems":true,"items":{"type":"string","format":"uuid"}},
                 "preset":{"type":"string","enum":["curtain-glass","white-concrete","dark-metal","balustrade-glass","context-mass","asphalt","park","water"]},
                 "name":{"type":"string","minLength":1,"maxLength":100},"baseColorHex":{"type":"string","minLength":7,"maxLength":7,"pattern":"^#[0-9a-fA-F]{6}$"},
                 "roughness":{"type":"number","minimum":0,"maximum":1},"metallic":{"type":"number","minimum":0,"maximum":1},
                 "opacity":{"type":"number","minimum":0,"maximum":1},"ior":{"type":"number","minimum":1,"maximum":2.5}}
                """, "[]", extra: ""","anyOf":[{"required":["layerNames"]},{"required":["objectIds"]}]"""),
            Tool("render_capture_views", """
                {"outputDirectory":{"type":"string","maxLength":2048},"filePrefix":{"type":"string","maxLength":100},
                 "width":{"type":"integer","minimum":64,"maximum":4096},"height":{"type":"integer","minimum":64,"maximum":4096},"overwrite":{"type":"boolean"},
                 "views":{"type":"array","minItems":1,"maxItems":32,"uniqueItems":true,"items":{"type":"string","maxLength":100}}}
                """, """["outputDirectory","filePrefix","views"]""", destructive: true)
        ];
    }
}
