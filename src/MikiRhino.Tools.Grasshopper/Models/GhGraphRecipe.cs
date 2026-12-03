using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Tools.Grasshopper.Engines;

namespace MikiRhino.Tools.Grasshopper.Models;

public sealed record GhGraphRecipe(string RecipeVersion, string Name, string Description,
    IReadOnlyList<GhRecipeNode> Nodes, IReadOnlyList<GhRecipeWire> Wires,
    IReadOnlyList<GhRecipeStage>? Stages = null, IReadOnlyList<GhBakeTarget>? BakeTargets = null,
    IReadOnlyList<GhPrototypeContract>? Contracts = null)
{
    [JsonIgnore] public IReadOnlyList<GhRecipeStage> EffectiveStages => Stages ?? GhRecipeStage.Canonical;
}

public sealed record GhRecipeStage(string Id, string Title, string ColorHex)
{
    public static IReadOnlyList<GhRecipeStage> Canonical { get; } = Array.AsReadOnly<GhRecipeStage>(
    [
        new("01_inputs", "Inputs", "#1e40af"), new("02_massing", "Massing / Form", "#047857"),
        new("03_facade", "Facade / Detail", "#0f766e"), new("04_metrics", "Metrics", "#b45309"),
        new("05_output", "Output", "#6d28d9")
    ]);
}

public sealed record GhRecipeNode(string Id, string Component, string StageId, string NickName,
    GhSliderSpec? Slider = null, bool? ToggleValue = null, string? PanelText = null, string? ScriptCode = null,
    GhRhinoBinding? RhinoBinding = null);

public sealed record GhSliderSpec([property: JsonRequired] double Min, [property: JsonRequired] double Max,
    [property: JsonRequired] double Value, int Decimals = 1, string? Unit = null);
public enum GhBindingKind { Selection, LayerName, ObjectIds }
public sealed record GhRhinoBinding([property: JsonRequired] GhBindingKind Kind, string? LayerName = null,
    IReadOnlyList<string>? ObjectIds = null);
public enum GhTreeModifier { None, Flatten, Graft, Simplify }
public sealed record GhRecipeWire(string FromNodeId, string FromOutput, string ToNodeId, string ToInput,
    GhTreeModifier TreeModifier = GhTreeModifier.None);
public sealed record GhBakeTarget(string NodeId, string OutputName, string LayerName, string? DisplayColorHex = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Optional = false);

// Restricted declarative checks, never executable expressions from an LLM.
public sealed record GhPrototypeContract(string Id, string Kind, string NodeId,
    string? OtherNodeId = null, double? MinimumM = null);
public sealed record GhContractCheck(string Id, string Status, string Spec, object? Actual, string FixHint);
public sealed record GhBakeObservation(string NodeId, int Count, bool Valid, bool ClosedSolids, double? HeightM);

public sealed record GhNodeBounds(double X, double Y, double Width, double Height);
public sealed record GhStageGroupBounds(string StageId, string Title, string ColorHex, GhNodeBounds Bounds,
    IReadOnlyList<string> NodeIds, Guid InstanceGuid);
public sealed record GhLayoutPlan(IReadOnlyDictionary<string, GhNodeBounds> Nodes, IReadOnlyList<GhStageGroupBounds> Groups);
public sealed record GhLiveBuildPlan(Guid DocumentId, GhGraphRecipe Recipe, IReadOnlyList<GhLiveNode> Nodes,
    IReadOnlyList<GhLiveWire> Wires, IReadOnlyList<GhStageGroupBounds> Groups);
public sealed record GhLiveNode(GhRecipeNode Node, Guid InstanceGuid, Guid TypeGuid, GhNodeBounds Bounds);
public sealed record GhLiveWire(GhRecipeWire Wire, int FromIndex, int ToIndex);

public sealed record GhRecipeIssue(string Code, string Message, string? NodeId = null);
public sealed record GhRecipeValidationResult(bool IsValid, IReadOnlyList<GhRecipeIssue> Errors, IReadOnlyList<GhRecipeIssue> Warnings);

public static class GhRecipeJson
{
    internal const int MaximumDepth = 16;
    public static JsonSerializerOptions Options { get; } = Create();

    public static T Read<T>(JsonElement element)
    {
        CheckShape(element, null, 0);
        return element.Deserialize<T>(Options) ?? throw new JsonException();
    }

    private static void CheckShape(JsonElement element, string? field, int depth)
    {
        if (depth > MaximumDepth) throw new JsonException();
        if (element.ValueKind == JsonValueKind.Object)
        {
            // A layout's node dictionary has one property per node. Other objects are fixed-size records.
            var limit = field == "nodes" ? GhRecipeValidator.MaximumNodes : 16;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                var name = property.Name;
                if (names.Count >= limit || name.Length > 64 || !names.Add(name)) throw new JsonException();
                CheckShape(property.Value, name, depth + 1);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var limit = field switch
            {
                "nodes" or "stages" or "bakeTargets" or "groups" or "nodeIds" => GhRecipeValidator.MaximumNodes,
                "objectIds" => 256,
                _ => GhRecipeValidator.MaximumWires // Includes the root patch-operation array.
            };
            if (element.GetArrayLength() > limit) throw new JsonException();
            foreach (var item in element.EnumerateArray()) CheckShape(item, null, depth + 1);
        }
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            MaxDepth = MaximumDepth, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
