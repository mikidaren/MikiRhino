using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Options.Localization;

namespace MikiRhino.Tools.Options;

public static class OptionsToolDefinitions
{
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") =>
    [
        new("options_present", OptionsI18n.Text("options.present.description", locale), Schema("""
        {"type":"object","properties":{"title":{"type":"string","minLength":1,"maxLength":256},"options":{"type":"array","minItems":2,"maxItems":4,"items":{"type":"object","properties":{
        "code":{"type":"string","enum":["A","B","C","D"]},"title":{"type":"string","minLength":1,"maxLength":256},"summary":{"type":"string","minLength":0,"maxLength":2048},
        "thumbnailDataUrl":{"type":"string","maxLength":1048576},"metrics":{"type":"object","properties":{"gfaM2":{"type":"number","minimum":0},"wwrPct":{"type":"number","minimum":0,"maximum":100},"far":{"type":"number","minimum":0},"openBimIssues":{"type":"integer","minimum":0},"envelopeCompliant":{"type":"boolean"},"customMetrics":{"type":"object","maxProperties":16,"additionalProperties":{"type":"string","minLength":0,"maxLength":256}}},"additionalProperties":false},
        "sourceKind":{"type":"string","enum":["GrasshopperParameters","RhinoPreviewGeometry"]},"targetId":{"type":"string","minLength":1,"maxLength":128},"parameterValues":{"type":"object","minProperties":1,"maxProperties":32,"additionalProperties":{"type":"number"}},"previewObjectIds":{"type":"array","minItems":1,"maxItems":256,"uniqueItems":true,"items":{"type":"string","format":"uuid"}}},
        "required":["code","title","summary","metrics","sourceKind","targetId"],"additionalProperties":false}}},"required":["title","options"],"additionalProperties":false}
        """), ReadOnly: false),
        new("options_preview", OptionsI18n.Text("options.preview.description", locale), SelectionSchema, ReadOnly: false),
        new("options_commit", OptionsI18n.Text("options.commit.description", locale), SelectionSchema, ReadOnly: false, Destructive: true),
        new("options_discard", OptionsI18n.Text("options.discard.description", locale), Schema("""
        {"type":"object","properties":{"setId":{"type":"string","minLength":1,"maxLength":128}},"required":["setId"],"additionalProperties":false}
        """), ReadOnly: false)
    ];
    private static JsonElement SelectionSchema => Schema("""
        {"type":"object","properties":{"setId":{"type":"string","minLength":1,"maxLength":128},"optionId":{"type":"string","minLength":1,"maxLength":128}},"required":["setId","optionId"],"additionalProperties":false}
        """);
    private static JsonElement Schema(string json) => JsonSerializer.Deserialize<JsonElement>(json);
}
