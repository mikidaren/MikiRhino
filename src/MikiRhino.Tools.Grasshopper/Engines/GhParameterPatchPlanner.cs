using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed class GhParameterPatchPlanner
{
    public const int MaximumPatches = 256;
    public const int MaximumPanelCharacters = 65536;

    public IReadOnlyList<GhParameterPatch> Plan(GhGraphSnapshot graph, IReadOnlyList<GhParameterRequest> requests,
        bool clamp = false, string locale = "en")
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count > MaximumPatches) throw GhI18n.Error("gh.invalidArguments", locale);
        var seen = new HashSet<Guid>();
        return requests.Select(request => PlanOne(graph.Parameters, request, seen, clamp, locale)).ToArray();
    }

    private static GhParameterPatch PlanOne(IReadOnlyList<GhParameterControl> controls, GhParameterRequest request,
        HashSet<Guid> seen, bool clamp, string locale)
    {
        var value = request.RequestedValue.ValueKind == JsonValueKind.Undefined
            ? JsonSerializer.SerializeToElement<object?>(null) : request.RequestedValue.Clone();
        GhParameterPatch Result(string key, GhParameterControl? control = null, JsonElement? normalized = null) =>
            new(request.Target, value, normalized.HasValue, GhI18n.Text(key, locale), key, control?.InstanceGuid, normalized);
        if (string.IsNullOrWhiteSpace(request.Target) || request.Target.Length > 256) return Result("gh.patch.missing");
        var byGuid = Guid.TryParse(request.Target, out var id);
        var matches = controls.Where(control => byGuid ? control.InstanceGuid == id : control.NickName == request.Target).ToArray();
        if (matches.Length == 0) return Result("gh.patch.missing");
        if (matches.Length != 1) return Result("gh.patch.ambiguous");
        var target = matches[0];
        if (target.InstanceGuid == Guid.Empty || !seen.Add(target.InstanceGuid)) return Result("gh.patch.duplicate", target);
        if (target.Locked || target.HasSources || target.HasExpression) return Result("gh.patch.locked", target);
        switch (target.Kind)
        {
            case GhParameterKind.Slider:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number)) return Result("gh.patch.type", target);
                if (target.Min is not { } min || target.Max is not { } max || min > max ||
                    target.Decimals is not (>= 0 and <= 12) || !Enum.IsDefined(target.Accuracy)) return Result("gh.patch.bounds", target);
                var outside = number < min || number > max;
                if (outside && !clamp) return Result("gh.patch.bounds", target);
                number = Math.Clamp(number, min, max);
                var digits = target.Accuracy == GhSliderAccuracy.Float ? target.Decimals.Value : 0;
                if (decimal.Round(number, digits) != number ||
                    target.Accuracy == GhSliderAccuracy.Even && number % 2 != 0 ||
                    target.Accuracy == GhSliderAccuracy.Odd && Math.Abs(number % 2) != 1)
                    return Result("gh.patch.precision", target);
                return Result(outside ? "gh.patch.clamped" : "gh.patch.valid", target, JsonSerializer.SerializeToElement(number));
            case GhParameterKind.Panel:
                return value.ValueKind == JsonValueKind.String && value.GetString()!.Length <= MaximumPanelCharacters && !value.GetString()!.Contains('\0')
                    ? Result("gh.patch.valid", target, value) : Result("gh.patch.type", target);
            case GhParameterKind.BooleanToggle:
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? Result("gh.patch.valid", target, value) : Result("gh.patch.type", target);
            default: return Result("gh.patch.type", target);
        }
    }
}
