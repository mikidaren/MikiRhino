using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed record GhNicknameSuggestion(Guid InstanceGuid, string OldNickName, string SuggestedNickName);
public sealed record GhNodeMove(Guid InstanceGuid, string StageId, GhNodeBounds Bounds);
public sealed record GhTidyPlan(IReadOnlyList<GhNodeMove> NodeMoves, IReadOnlyList<GhStageGroupBounds> Groups,
    IReadOnlyList<GhNicknameSuggestion> NicknameSuggestions);

public sealed class GhCanvasTidyEngine
{
    private static readonly IReadOnlyDictionary<Guid, GhComponentDefinition> Catalog =
        GhComponentCatalog.Standard.Components.Values.ToDictionary(d => d.TypeGuid);

    private static string LayoutName(string document) => "tidy/" + document;

    public static IReadOnlyDictionary<Guid, string> StageGroupIds(Guid documentId) => GhRecipeStage.Canonical.ToDictionary(
        stage => GhAutoLayoutEngine.StableId(LayoutName(documentId.ToString("D")), "group", stage.Id), stage => stage.Id);

    public GhTidyPlan Plan(GhGraphSnapshot snapshot, bool renameGenericSliders = true, string locale = "en")
    {
        if (snapshot.Components.Count > GhxGraphParser.MaximumComponents || snapshot.Wires.Count > 100000)
            throw GhI18n.Error("gh.graphTooLarge", locale);
        var nodes = snapshot.Components.OrderBy(n => n.InstanceGuid).ToArray();
        var ids = nodes.Select(n => n.InstanceGuid).ToHashSet();
        if (ids.Count != nodes.Length || ids.Contains(Guid.Empty) || snapshot.Wires.Any(w =>
            w.SourceComponentGuid is not Guid source || !ids.Contains(source) || !ids.Contains(w.TargetComponentGuid)))
            throw GhI18n.Error("gh.recipe.endpoint", locale);
        var byId = nodes.ToDictionary(n => n.InstanceGuid);
        var edges = snapshot.Wires.Select(w => (From: w.SourceComponentGuid!.Value, To: w.TargetComponentGuid)).Distinct().ToArray();
        var incoming = edges.ToLookup(w => w.To, w => w.From);
        var outgoing = edges.ToLookup(w => w.From, w => w.To);
        var targetPorts = snapshot.Wires.ToLookup(w => w.SourceComponentGuid);
        var pending = nodes.ToDictionary(n => n.InstanceGuid, n => incoming[n.InstanceGuid].Count());
        var ready = new Queue<Guid>(nodes.Select(n => n.InstanceGuid).Where(id => pending[id] == 0));
        var stages = new Dictionary<Guid, int>();
        var controls = snapshot.Parameters.ToDictionary(p => p.InstanceGuid);
        var suggestions = new List<GhNicknameSuggestion>();
        var layoutNodes = new List<GhAutoLayoutEngine.LayoutNode>();
        while (ready.TryDequeue(out var id))
        {
            var node = byId[id];
            var def = Catalog.GetValueOrDefault(node.TypeGuid);
            var stage = def?.CanonicalName switch
            {
                "NumberSlider" or "BooleanToggle" or "GeometryPipeline" => 0,
                "CustomPreview" => 4,
                "Area" or "Volume" or "Distance" or "CurveLength" or "ListLength" or "Bounds" => 3,
                "Contour" or "DivideCurve" or "DivideSurface" or "OffsetCurve" or "Isotrim" => 2,
                _ when controls.ContainsKey(id) && !incoming[id].Any() => 0,
                _ when !incoming[id].Any() && (def?.IsStandalone == true || outgoing[id].Any() && def is null) => 0,
                _ when !outgoing[id].Any() => 4,
                _ => 1
            };
            stages[id] = Math.Max(stage, incoming[id].Select(parent => stages[parent]).DefaultIfEmpty(0).Max());
            var name = node.NickName;
            if (renameGenericSliders && !node.Locked && controls.ContainsKey(id) && Generic(name))
            {
                var wire = targetPorts[id].Where(w => !string.IsNullOrWhiteSpace(w.TargetPortName))
                    .OrderBy(w => w.TargetComponentGuid).ThenBy(w => w.TargetParameterGuid).FirstOrDefault();
                if (wire is not null)
                {
                    var target = byId[wire.TargetComponentGuid];
                    name = (Catalog.GetValueOrDefault(target.TypeGuid)?.CanonicalName, wire.TargetPortName) switch
                    {
                        ("Rotate", "Angle") => "Rotation Angle",
                        ("Extrude", "Direction" or "Factor" or "Z") => "Extrusion Height",
                        _ => $"{target.Name} {wire.TargetPortName}".Trim()
                    };
                    if (name.Length > 96) name = string.Concat(name.EnumerateRunes().Take(48));
                    if (name != node.NickName) suggestions.Add(new(id, node.NickName, name));
                }
            }
            static double Size(double? value, int fallback) => value is > 0 and < 100000 && double.IsFinite(value.Value) ? value.Value : fallback;
            layoutNodes.Add(new(id.ToString("D"), GhRecipeStage.Canonical[stages[id]].Id,
                Math.Max(Size(node.Width, def?.Width ?? 160), 30 + 8 * name.Length), Size(node.Height, def?.Height ?? 80)));
            foreach (var target in outgoing[id]) if (--pending[target] == 0) ready.Enqueue(target);
        }
        if (stages.Count != nodes.Length) throw GhI18n.Error("gh.recipe.cycle", locale);
        var layout = GhAutoLayoutEngine.Layout(LayoutName(snapshot.DocumentId?.ToString("D") ?? snapshot.DocumentName),
            GhRecipeStage.Canonical, layoutNodes.ToArray(), edges.Select(w => (w.From.ToString("D"), w.To.ToString("D"))),
            80, 36, includeEmptyStages: true);
        return new(nodes.Select(n => new GhNodeMove(n.InstanceGuid, GhRecipeStage.Canonical[stages[n.InstanceGuid]].Id,
            layout.Nodes[n.InstanceGuid.ToString("D")])).ToArray(), layout.Groups, suggestions.OrderBy(s => s.InstanceGuid).ToArray());
    }

    private static bool Generic(string name) => name.Trim() is "Number Slider" or "Slider" or "Panel" or "Boolean Toggle" ||
        name.Trim() is [var letter] && char.IsLetter(letter);
}
