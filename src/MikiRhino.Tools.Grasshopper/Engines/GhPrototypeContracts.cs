using System.Globalization;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Evaluate a bounded declaration against actual native observations; expected inputs are never observations.</summary>
public static class GhPrototypeContracts
{
    public static IReadOnlyList<GhContractCheck> Evaluate(GhGraphRecipe recipe, IReadOnlyList<GhBakeObservation> observations,
        double effectiveToleranceM, double? clearanceLowerBoundM, string locale = "en")
    {
        if (recipe.Contracts is not { Count: > 0 }) return [];
        var byNode = observations.ToDictionary(o => o.NodeId, StringComparer.Ordinal);
        var checks = new List<GhContractCheck>();
        double? Value(string name) => recipe.Nodes.SingleOrDefault(n => n.NickName == name && n.Slider is not null)?.Slider?.Value;
        bool? Toggle(string name) => recipe.Nodes.SingleOrDefault(n => n.NickName == name && n.Component == "BooleanToggle")?.ToggleValue;
        string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        void Add(GhPrototypeContract rule, bool pass, string spec, object? actual, string fix)
            => checks.Add(new(rule.Id, pass ? "PASS" : "FAIL", spec, actual, GhI18n.Text(fix, locale)));
        var floors = Value("floor_count");
        var floorHeight = Value("floor_height_m");
        foreach (var rule in recipe.Contracts)
        {
            switch (rule.Kind)
            {
                case "floor-count":
                    if (byNode.TryGetValue(rule.NodeId, out var slabs))
                        Add(rule, floors is { } n && slabs.Valid && slabs.ClosedSolids && slabs.Count == n,
                            "occupied slabs == floor_count", slabs.Count, "gh.contract.floorCount");
                    break;
                case "solid-breps":
                    // Only the declared envelope may be an intentionally open Brep.
                    var solidObservations = observations.Where(o => o.NodeId != rule.NodeId).ToArray();
                    var envelopeValid = !byNode.TryGetValue(rule.NodeId, out var envelope) || envelope.Count > 0 && envelope.Valid;
                    var errors = solidObservations.Where(o => !o.Valid || o.Count > 0 && !o.ClosedSolids ||
                        ExpectedCount(recipe, o.NodeId) is int expected && o.Count != expected).Select(o => o.NodeId).ToArray();
                    Add(rule, envelopeValid && errors.Length == 0 && observations.Any(o => o.Count > 0),
                        "valid envelope; all solid outputs closed and enabled detail counts match",
                        new { invalidNodeIds = errors, envelopeValid, counts = observations.Select(o => new { o.NodeId, o.Count }) },
                        "gh.contract.solids");
                    break;
                case "height":
                    if (byNode.TryGetValue(rule.NodeId, out var roof))
                    {
                        var expectedHeight = floors * floorHeight;
                        var tolerance = Math.Max(effectiveToleranceM, Value("tolerance_m") ?? 0);
                        var pass = roof.Valid && roof.Count > 0 && expectedHeight is { } height &&
                            roof.HeightM is { } observed && double.IsFinite(observed) && double.IsFinite(tolerance) && tolerance > 0 &&
                            Math.Abs(observed - height) <= tolerance;
                        Add(rule, pass, $"heightM == floor_count * floor_height_m; toleranceM={F(tolerance)}",
                            roof.HeightM, "gh.contract.height");
                    }
                    break;
                case "core-clearance":
                    // Disabled optional core has no clearance obligation; partial batches
                    // report only the checks they actually cover.
                    if (Toggle("include_core_podium_crown") == false) break;
                    if (rule.OtherNodeId is { } other && byNode.TryGetValue(rule.NodeId, out var core) &&
                        byNode.TryGetValue(other, out var facade))
                    {
                        var minimum = rule.MinimumM ?? double.PositiveInfinity;
                        Add(rule, core.Count == 1 && core.Valid && core.ClosedSolids && facade.Valid && facade.Count > 0 &&
                            clearanceLowerBoundM is { } bound && double.IsFinite(bound) && bound >= minimum,
                            $"conservative measured clearance lower bound >= {F(minimum)} m",
                            clearanceLowerBoundM, "gh.contract.clearance");
                    }
                    break;
                default: throw GhI18n.Error("gh.recipe.bake", locale);
            }
        }
        return checks;
    }

    // Named detail outputs in the packaged prototype have a closed, fixed count contract.
    // For other recipes only explicitly declared generic geometry checks are evaluated.
    private static int? ExpectedCount(GhGraphRecipe recipe, string node)
    {
        if (recipe.Name != "Twisted Tower") return null;
        var floors = recipe.Nodes.SingleOrDefault(n => n.Id == "input_floor_count")?.Slider?.Value;
        var mullions = recipe.Nodes.SingleOrDefault(n => n.Id == "input_mullion_count")?.Slider?.Value;
        var rails = recipe.Nodes.SingleOrDefault(n => n.Id == "input_include_balustrades")?.ToggleValue;
        var core = recipe.Nodes.SingleOrDefault(n => n.Id == "input_include_core_podium_crown")?.ToggleValue;
        if (floors is not { } n || n is < 6 or > 60 || n != Math.Truncate(n)) return null;
        var count = (int)n;
        return node switch
        {
            "slabs_output" => count,
            "mullions_output" when mullions is { } m && m is >= 0 and <= 48 && m == Math.Truncate(m)
                => m == 0 ? 0 : count * ((int)m + 1),
            "balustrade_output" or "handrail_output" when rails.HasValue => rails.Value ? count : 0,
            "core_output" or "podium_output" or "crown_output" when core.HasValue => core.Value ? 1 : 0,
            _ => null
        };
    }
}
