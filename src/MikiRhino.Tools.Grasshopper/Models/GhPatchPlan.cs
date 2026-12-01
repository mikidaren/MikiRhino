using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Tools.Grasshopper.Models;

public sealed record GhPatchOperation(string Op, GhRecipeNode? Node = null, string? NodeId = null,
    GhRecipeWire? Wire = null, GhSliderSpec? Slider = null, string? ScriptCode = null);

public sealed record GhPatchPlan(IReadOnlyList<GhPatchOperation> Operations)
{
    public GhGraphRecipe Apply(GhGraphRecipe recipe, string locale = "en", GhComponentCatalog? catalog = null)
    {
        var validator = new GhRecipeValidator(catalog);
        validator.RequireValid(recipe, locale);
        if (Operations is not { Count: > 0 and <= GhRecipeValidator.MaximumWires }) throw GhI18n.Error("gh.patch.operation", locale);
        var nodes = recipe.Nodes.ToList();
        var wires = recipe.Wires.ToList();
        var targets = recipe.BakeTargets?.ToList();
        foreach (var op in Operations)
        {
            if (op is null) throw GhI18n.Error("gh.patch.operation", locale);
            var index = nodes.FindIndex(n => n.Id == op.NodeId);
            var wireIndex = op.Wire is null ? -1 : wires.FindIndex(w => w.FromNodeId == op.Wire.FromNodeId && w.FromOutput == op.Wire.FromOutput
                && w.ToNodeId == op.Wire.ToNodeId && w.ToInput == op.Wire.ToInput);
            switch (op)
            {
                case { Op: "addNode", Node: { } node, NodeId: null, Slider: null, Wire: null, ScriptCode: null }
                    when nodes.All(n => n.Id != node.Id):
                    nodes.Add(node);
                    break;
                case { Op: "removeNode", Node: null, Wire: null, Slider: null, ScriptCode: null } when index >= 0:
                    nodes.RemoveAt(index);
                    wires.RemoveAll(w => w.FromNodeId == op.NodeId || w.ToNodeId == op.NodeId);
                    targets?.RemoveAll(t => t.NodeId == op.NodeId);
                    break;
                case { Op: "addWire", Wire: { } added, Node: null, NodeId: null, Slider: null, ScriptCode: null } when wireIndex < 0:
                    wires.Add(added);
                    break;
                case { Op: "removeWire", Wire: not null, Node: null, NodeId: null, Slider: null, ScriptCode: null } when wireIndex >= 0:
                    wires.RemoveAt(wireIndex);
                    break;
                case { Op: "setTreeModifier", Wire: { } updated, Node: null, NodeId: null, Slider: null, ScriptCode: null } when wireIndex >= 0:
                    wires[wireIndex] = updated;
                    break;
                case { Op: "updateSliderDomain", Slider: { } slider, Node: null, Wire: null, ScriptCode: null }
                    when index >= 0 && nodes[index].Component == "NumberSlider":
                    nodes[index] = nodes[index] with { Slider = slider };
                    break;
                case { Op: "updateScript", ScriptCode: { } code, Node: null, Wire: null, Slider: null }
                    when index >= 0 && nodes[index].Component == "Python3Script":
                    nodes[index] = nodes[index] with { ScriptCode = code };
                    break;
                default: throw GhI18n.Error("gh.patch.operation", locale);
            }
        }
        var result = recipe with { Nodes = nodes, Wires = wires, BakeTargets = targets };
        validator.RequireValid(result, locale);
        return result;
    }
}
