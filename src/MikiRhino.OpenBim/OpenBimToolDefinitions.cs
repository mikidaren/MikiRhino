using System.Text.Json;
using MikiRhino.OpenBim.Models;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim.Localization;

namespace MikiRhino.OpenBim;
public static class OpenBimToolDefinitions
{
    public static readonly string[] Topics = ["tools", "project", "levels", "grids", "spaces", "walls", "slabs", "openings", "stairs", "types", "instances"];
    public static JsonElement ProjectSchema { get; } = JsonSerializer.SerializeToElement(Schema(typeof(BuildingProject)));
    public static JsonElement PatchSchema { get; } = JsonSerializer.SerializeToElement(Schema(typeof(ProjectPatch)));

    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en")
    {
        ToolDescriptor Tool(string name, string properties, bool readOnly = true)
        {
            using var doc = JsonDocument.Parse("{\"type\":\"object\",\"properties\":" + properties + ",\"additionalProperties\":false}");
            return new("openbim_" + name, OpenBimI18n.Text("openbim." + name, locale), doc.RootElement.Clone(), ReadOnly: readOnly, Destructive: !readOnly);
        }
        var topic = new { type = "string", @enum = Topics };
        return [
            Tool("catalog", JsonSerializer.Serialize(new { topic })),
            Tool("apply", JsonSerializer.Serialize(new { project = ProjectSchema, patch = PatchSchema }), false),
            Tool("inspect", "{}"),
            Tool("review_spatial", """{"highlight":{"type":"boolean"}}""")
        ];
    }

    private static object Schema(Type type)
    {
        if (type == typeof(string)) return new { type = "string" };
        if (type == typeof(int)) return new { type = "integer" };
        if (type == typeof(double)) return new { type = "number" };
        if (type == typeof(bool)) return new { type = "boolean" };
        if (type.IsArray) return new { type = "array", items = Schema(type.GetElementType()!), maxItems = 1000 };
        var properties = type.GetProperties().ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name), p => Schema(p.PropertyType));
        var required = type.GetConstructors().SelectMany(c => c.GetParameters()).Where(p => !p.HasDefaultValue)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name!)).ToList();
        if (type == typeof(BuildingProject)) required.AddRange(["projectId", "name", "levels"]);
        return new { type = "object", properties, required, additionalProperties = false };
    }
}
