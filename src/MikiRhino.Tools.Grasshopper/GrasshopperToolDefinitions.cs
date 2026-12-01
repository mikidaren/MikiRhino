using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Tools.Grasshopper;

public static class GrasshopperToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") =>
    [
        new("gh_inspect_graph", GhI18n.Text("gh.inspect.description", locale), Schema("""
            {"type":"object","properties":{"ghxPath":{"type":"string","maxLength":4096}},"required":[],"additionalProperties":false}
            """), ReadOnly: true),
        // Solving an existing definition can execute arbitrary scripts or bake Rhino objects.
        new("gh_set_parameters", GhI18n.Text("gh.parameters.description", locale), Schema("""
            {"type":"object","properties":{"ghDocumentId":{"type":"string","pattern":"^[1-9][0-9]{0,19}$"},"clamp":{"type":"boolean"},"patches":{"type":"array","minItems":1,"maxItems":256,"items":{"type":"object","properties":{"target":{"type":"string","minLength":1,"maxLength":256},"value":{"anyOf":[{"type":"number"},{"type":"string"},{"type":"boolean"}]}},"required":["target","value"],"additionalProperties":false}}},"required":["ghDocumentId","patches"],"additionalProperties":false}
            """), Destructive: true),
        new("gh_patch_script_component", GhI18n.Text("gh.script.description", locale), Schema("""
            {"type":"object","properties":{"ghDocumentId":{"type":"string","pattern":"^[1-9][0-9]{0,19}$"},"target":{"type":"string","minLength":1,"maxLength":256},"code":{"type":"string","maxLength":262144},"expectedSourceHash":{"type":"string","minLength":64,"maxLength":64}},"required":["ghDocumentId","target"],"additionalProperties":false}
            """), Destructive: true),
        new("gh_build_graph", GhI18n.Text("gh.build.description", locale), GhRecipeSchemas.Build, Destructive: true),
        new("gh_patch_graph", GhI18n.Text("gh.graphPatch.description", locale), GhRecipeSchemas.Patch, Destructive: true),
        new("gh_bake_outputs", GhI18n.Text("gh.bake.description", locale), GhRecipeSchemas.Bake, Destructive: true)
    ];

    private static JsonElement Schema(string json) => JsonSerializer.Deserialize<JsonElement>(json);
}
