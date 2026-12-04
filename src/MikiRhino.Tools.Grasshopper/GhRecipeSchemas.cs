using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper;

internal static class GhRecipeSchemas
{
    private static object Text(int max, int min = 1) => new { type = "string", minLength = min, maxLength = max };
    private static object Enum(params string[] values) => new { type = "string", @enum = values };
    private static object ArrayOf(object items, int max, int min = 0) => new { type = "array", items, minItems = min, maxItems = max };
    private static Dictionary<string, object> Obj(string[] required, params (string Key, object Schema)[] fields) =>
        new() { ["type"] = "object", ["properties"] = fields.ToDictionary(f => f.Key, f => f.Schema),
            ["required"] = required, ["additionalProperties"] = false };
    private static readonly object Slug = new { type = "string", pattern = "^[a-zA-Z0-9_-]{1,64}$" };
    private static readonly object Color = new { type = "string", pattern = "^#[a-fA-F0-9]{6}$" };
    private static readonly object DocumentId = new { type = "string", pattern = "^[1-9][0-9]{0,19}$" };
    private static readonly object Path = new { type = "string", minLength = 5, maxLength = 4096, pattern = "\\.[gG][hH][xX]$" };
    private static readonly object Number = new { type = "number" };
    private static readonly object Boolean = new { type = "boolean" };
    private static readonly object Slider = Obj(["min","max","value"], ("min", Number), ("max", Number), ("value", Number),
        ("decimals", new { type = "integer", minimum = 0, maximum = 6 }), ("unit", Text(64)));
    private static readonly object Binding = Obj(["kind"], ("kind", Enum(System.Enum.GetNames<GhBindingKind>())),
        ("layerName", Text(256)), ("objectIds", ArrayOf(new { type = "string", format = "uuid" }, 256, 1)));
    private static readonly object Wire = Obj(["fromNodeId","fromOutput","toNodeId","toInput"],
        ("fromNodeId", Slug), ("fromOutput", Text(64)), ("toNodeId", Slug), ("toInput", Text(64)),
        ("treeModifier", Enum(System.Enum.GetNames<GhTreeModifier>())));
    private static readonly object Stage = Obj(["id","title","colorHex"], ("id", Slug), ("title", Text(256)), ("colorHex", Color));
    private static readonly object Target = Obj(["nodeId","outputName","layerName"], ("nodeId", Slug),
        ("outputName", Text(64)), ("layerName", Text(256)), ("displayColorHex", Color), ("optional", Boolean));
    private static readonly object Contract = Obj(["id","kind","nodeId"], ("id", Slug),
        ("kind", Enum("floor-count", "solid-breps", "height", "core-clearance")), ("nodeId", Slug),
        ("otherNodeId", Slug), ("minimumM", new { type = "number", minimum = 0, maximum = 100 }));
    private static object Component()
    {
        var definitions = GhComponentCatalog.Standard.Components.Values.OrderBy(d => d.CanonicalName, StringComparer.Ordinal).ToArray();
        return new { type = "string", @enum = definitions.Select(d => d.CanonicalName),
            description = string.Join("\n", definitions.Select(d => $"{d.CanonicalName} [{string.Join(", ", d.Inputs.Select(p => p.PortName))}] → [{string.Join(", ", d.Outputs.Select(p => p.PortName))}]")) };
    }
    private static readonly object Node = Obj(["id","component","stageId","nickName"], ("id", Slug),
        ("component", Component()),
        ("stageId", Slug), ("nickName", Text(256)), ("slider", Slider), ("toggleValue", Boolean),
        ("panelText", Text(65536, 0)), ("scriptCode", Text(262144, 0)), ("rhinoBinding", Binding));
    private static readonly object Recipe = Obj(["recipeVersion","name","description","nodes","wires"],
        ("recipeVersion", Enum("1.0")), ("name", Text(256)), ("description", Text(4096, 0)),
        ("stages", ArrayOf(Stage, 200, 1)), ("nodes", ArrayOf(Node, 200, 1)), ("wires", ArrayOf(Wire, 400)),
        ("bakeTargets", ArrayOf(Target, 200)), ("contracts", ArrayOf(Contract, 16)));

    internal static JsonElement Build { get; } = JsonSerializer.SerializeToElement(
        Obj(["recipe"], ("recipe", Recipe), ("exportPath", Path), ("openInLiveGh", Boolean)));
    internal static JsonElement Bake { get; } = JsonSerializer.SerializeToElement(
        Obj(["ghDocumentId"], ("ghDocumentId", DocumentId), ("nodeTargets", ArrayOf(Slug, 200, 1)), ("targetLayer", Text(256))));
    internal static JsonElement Patch { get; } = PatchSchema();

    private static JsonElement PatchSchema()
    {
        object Operation(string op, params (string Key, object Schema)[] args) =>
            Obj(["op", .. args.Select(a => a.Key)], [("op", Enum(op)), .. args]);
        var operation = Obj(["op"], ("op", Enum("addNode", "removeNode", "addWire", "removeWire", "setTreeModifier", "updateSliderDomain", "updateScript")),
            ("node", Node), ("wire", Wire), ("nodeId", Slug), ("slider", Slider), ("scriptCode", Text(262144, 0)));
        operation["oneOf"] = new[] {
            Operation("addNode", ("node", Node)), Operation("removeNode", ("nodeId", Slug)),
            Operation("addWire", ("wire", Wire)), Operation("removeWire", ("wire", Wire)), Operation("setTreeModifier", ("wire", Wire)),
            Operation("updateSliderDomain", ("nodeId", Slug), ("slider", Slider)),
            Operation("updateScript", ("nodeId", Slug), ("scriptCode", Text(262144, 0))) };
        var patch = Obj(["operations"], ("ghDocumentId", DocumentId), ("ghxPath", Path), ("operations", ArrayOf(operation, 400, 1)));
        patch["oneOf"] = new[] { new { required = new[] { "ghDocumentId" } }, new { required = new[] { "ghxPath" } } };
        return JsonSerializer.SerializeToElement(patch);
    }
}
