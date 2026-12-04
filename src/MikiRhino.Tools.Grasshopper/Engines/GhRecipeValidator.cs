using System.Text.RegularExpressions;
using System.Xml;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Grasshopper.Serialization;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed partial class GhRecipeValidator(GhComponentCatalog? catalog = null)
{
    public const int MaximumNodes = 200;
    public const int MaximumWires = 400;
    private readonly GhComponentCatalog _catalog = catalog ?? GhComponentCatalog.Standard;

    public GhRecipeValidationResult Validate(GhGraphRecipe? recipe, string locale = "en")
    {
        var errors = new List<GhRecipeIssue>();
        var warnings = new List<GhRecipeIssue>();
        GhRecipeIssue Issue(string key, string? id) => new(key, GhI18n.Text(key, locale), id);
        void Error(string key, string? id = null) => errors.Add(Issue(key, id));
        GhRecipeValidationResult Result() => new(errors.Count == 0, errors, warnings);
        if (recipe is null || recipe.RecipeVersion != "1.0") Error("gh.recipe.version");
        if (recipe?.Nodes is not { Count: > 0 and <= MaximumNodes } || recipe.Wires is not { Count: <= MaximumWires }
            || recipe.EffectiveStages.Count is < 1 or > MaximumNodes || recipe.BakeTargets?.Count > MaximumNodes ||
            recipe.Contracts?.Count > 16)
        {
            Error("gh.recipe.count");
            return Result();
        }

        if (!Text(recipe.Name, 256) || !Text(recipe.Description, 4096, allowEmpty: true)) Error("gh.recipe.text");
        var stages = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stage in recipe.EffectiveStages)
            if (stage is null || !Slug(stage.Id) || !Text(stage.Title, 256) || !Color(stage.ColorHex)
                || !stages.TryAdd(stage.Id, stages.Count)) Error("gh.recipe.stage");

        var nodes = new Dictionary<string, GhRecipeNode>(StringComparer.Ordinal);
        var definitions = new Dictionary<string, GhComponentDefinition>(StringComparer.Ordinal);
        long totalText = 0;
        long references = 0;
        foreach (var node in recipe.Nodes)
        {
            if (node is null || !Slug(node.Id) || !nodes.TryAdd(node.Id, node))
            {
                Error("gh.recipe.id");
                continue;
            }
            if (node.StageId is null || !stages.ContainsKey(node.StageId)) Error("gh.recipe.stage", node.Id);
            if (node.Component is null || !_catalog.Components.TryGetValue(node.Component, out var definition))
                Error("gh.recipe.component", node.Id);
            else definitions.Add(node.Id, definition);
            if (!Text(node.NickName, 256) || node.PanelText is { } panel && !Text(panel, 65536, true)
                || node.ScriptCode is { } script && !Text(script, GhOutputBudget.MaximumSourceCharacters, true))
                Error("gh.recipe.text", node.Id);
            totalText += (node.PanelText?.Length ?? 0) + (node.ScriptCode?.Length ?? 0);
            if ((node.Component == "NumberSlider") != (node.Slider is not null) || node.Slider is { } slider &&
                (!Representable(slider.Min) || !Representable(slider.Max) || !Representable(slider.Value)
                 || slider.Min >= slider.Max || slider.Value < slider.Min || slider.Value > slider.Max
                 || slider.Decimals is < 0 or > 6 || !Precision(slider) || slider.Unit is { } unit && !Text(unit, 64))) Error("gh.recipe.slider", node.Id);
            if (node.ToggleValue is not null && node.Component != "BooleanToggle"
                || node.PanelText is not null && node.Component != "Panel"
                || node.ScriptCode is not null && node.Component != "Python3Script") Error("gh.recipe.options", node.Id);
            if (node.RhinoBinding is { } binding)
            {
                references += binding.ObjectIds?.Count ?? 0;
                if (!ValidBinding(node.Component, binding)) Error("gh.recipe.binding", node.Id);
            }
        }
        if (references > 4096) Error("gh.recipe.binding");
        if (totalText > 524288) Error("gh.recipe.text");

        var incoming = nodes.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        var consumers = nodes.Keys.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
        var endpoints = new HashSet<(string, string, string, string)>();
        var targetModifiers = new Dictionary<(string, string), GhTreeModifier>();
        var listInputs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var wire in recipe.Wires)
        {
            if (wire is null || wire.FromNodeId is null || !definitions.TryGetValue(wire.FromNodeId, out var source)
                || wire.ToNodeId is null || !definitions.TryGetValue(wire.ToNodeId, out var target))
            {
                Error("gh.recipe.endpoint");
                continue;
            }
            var output = source.Outputs.FirstOrDefault(p => p.PortName == wire.FromOutput);
            if (output is null || !target.Inputs.Any(p => p.PortName == wire.ToInput))
            {
                var key = "gh.recipe.port";
                var names = $" {source.CanonicalName} [{string.Join(", ", source.Outputs.Select(p => p.PortName))}] → " +
                    $"{target.CanonicalName} [{string.Join(", ", target.Inputs.Select(p => p.PortName))}]";
                errors.Add(new(key, GhI18n.Text(key, locale) + names, wire.ToNodeId));
                continue;
            }
            if (!endpoints.Add((wire.FromNodeId, wire.FromOutput, wire.ToNodeId, wire.ToInput)))
                Error("gh.recipe.duplicateWire", wire.ToNodeId);
            if (!Enum.IsDefined(wire.TreeModifier) || targetModifiers.TryGetValue((wire.ToNodeId, wire.ToInput), out var prior)
                && prior != wire.TreeModifier) Error("gh.recipe.modifier", wire.ToNodeId);
            targetModifiers[(wire.ToNodeId, wire.ToInput)] = wire.TreeModifier;
            var fromStage = nodes[wire.FromNodeId].StageId;
            var toStage = nodes[wire.ToNodeId].StageId;
            if (fromStage is not null && stages.TryGetValue(fromStage, out var a)
                && toStage is not null && stages.TryGetValue(toStage, out var b) && a > b)
                Error("gh.recipe.stageOrder", wire.ToNodeId);
            if (output.IsListByDefault && wire.TreeModifier is GhTreeModifier.None or GhTreeModifier.Simplify)
                listInputs[wire.ToNodeId] = listInputs.GetValueOrDefault(wire.ToNodeId) + 1;
            consumers[wire.FromNodeId].Add(wire.ToNodeId);
            incoming[wire.ToNodeId]++;
        }

        var ready = new Queue<string>(incoming.Where(p => p.Value == 0).Select(p => p.Key));
        var visited = 0;
        while (ready.TryDequeue(out var id))
        {
            visited++;
            foreach (var next in consumers[id])
                if (--incoming[next] == 0) ready.Enqueue(next);
        }
        if (visited != nodes.Count) Error("gh.recipe.cycle");
        var baked = new HashSet<(string, string)>();
        foreach (var target in recipe.BakeTargets ?? [])
            if (target is null || target.NodeId is null || !definitions.TryGetValue(target.NodeId, out var definition)
                || !definition.Outputs.Any(p => p.PortName == target.OutputName)
                || !Text(target.LayerName, 256) || target.DisplayColorHex is { } color && !Color(color)
                || !baked.Add((target.NodeId, target.OutputName))) Error("gh.recipe.bake");

        var contractIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contract in recipe.Contracts ?? [])
        {
            bool HasControl(string name) => recipe.Nodes.Any(n => n.NickName == name && n.Slider is not null);
            if (contract is null || !Slug(contract.Id) || !contractIds.Add(contract.Id) ||
                !baked.Any(t => t.Item1 == contract.NodeId) ||
                !(contract.Kind switch
                {
                    "floor-count" => contract.OtherNodeId is null && contract.MinimumM is null && HasControl("floor_count"),
                    "solid-breps" => contract.OtherNodeId is null && contract.MinimumM is null,
                    "height" => contract.OtherNodeId is null && contract.MinimumM is null &&
                        HasControl("floor_count") && HasControl("floor_height_m") && HasControl("tolerance_m"),
                    "core-clearance" => contract.OtherNodeId is { } other && other != contract.NodeId &&
                        baked.Any(t => t.Item1 == other) && contract.MinimumM is >= 0 and <= 100,
                    _ => false
                })) Error("gh.recipe.bake", contract?.NodeId);
        }

        foreach (var id in nodes.Keys.Order(StringComparer.Ordinal))
        {
            if (listInputs.GetValueOrDefault(id) >= 2) warnings.Add(Issue("gh.recipe.treeMismatch", id));
            if (consumers[id].Count == 0 && !baked.Any(p => p.Item1 == id)
                && (nodes[id].StageId != recipe.EffectiveStages[^1]?.Id || nodes[id].Component == "NumberSlider"))
                warnings.Add(Issue("gh.recipe.unused", id));
        }
        return Result();
    }

    internal void RequireValid(GhGraphRecipe recipe, string locale = "en")
    {
        var result = Validate(recipe, locale);
        if (!result.IsValid) throw GhI18n.Error(result.Errors[0].Code, locale);
    }

    private static bool ValidBinding(string? component, GhRhinoBinding binding) =>
        component is "CurveParam" or "BrepParam" or "GeometryPipeline" && (binding.Kind switch
        {
            GhBindingKind.LayerName => Text(binding.LayerName, 256) && binding.ObjectIds is null,
            GhBindingKind.Selection => binding.LayerName is null && binding.ObjectIds is null && component != "GeometryPipeline",
            GhBindingKind.ObjectIds => binding.LayerName is null && component != "GeometryPipeline" &&
                binding.ObjectIds is { Count: > 0 and <= 256 } ids && ids.All(v => Guid.TryParse(v, out var id) && id != Guid.Empty)
                && ids.Select(Guid.Parse).Distinct().Count() == ids.Count,
            _ => false
        });

    private static bool Precision(GhSliderSpec slider)
    {
        var min = (decimal)slider.Min;
        var max = (decimal)slider.Max;
        var value = (decimal)slider.Value;
        return min < max && decimal.Round(value, slider.Decimals) == value;
    }

    private static bool Representable(double value)
    {
        if (!double.IsFinite(value)) return false;
        try { return value == (double)(decimal)value || Math.Abs(value) >= 1e-28 && Math.Abs(value) < (double)decimal.MaxValue; }
        catch (OverflowException) { return false; }
    }

    private static bool Slug(string? value) => value is { Length: > 0 and <= 64 } && SlugPattern().IsMatch(value);
    private static bool Color(string? value) => value is { Length: 7 } && ColorPattern().IsMatch(value);
    private static bool Text(string? value, int limit, bool allowEmpty = false)
    {
        if (value is null || value.Length > limit || !allowEmpty && string.IsNullOrWhiteSpace(value)) return false;
        try { XmlConvert.VerifyXmlChars(value); return true; }
        catch (XmlException) { return false; }
    }
    [GeneratedRegex(@"\A[a-zA-Z0-9_-]+\z")] private static partial Regex SlugPattern();
    [GeneratedRegex(@"\A#[a-fA-F0-9]{6}\z")] private static partial Regex ColorPattern();
}
