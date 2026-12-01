using System.Numerics;
using System.Text.Json;

namespace MikiRhino.Host.Abstractions.Bridge;

/// <summary>Projects bounded numeric skill arguments onto a legal, zero-origin value lattice.</summary>
public static class PythonParameterControls
{
    public static IReadOnlyList<ParameterControlItem> Create(JsonElement parameters, JsonElement arguments)
    {
        if (parameters.ValueKind != JsonValueKind.Object || arguments.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object) return [];
        var controls = new List<ParameterControlItem>();
        foreach (var property in properties.EnumerateObject())
        {
            var rule = property.Value;
            if (rule.ValueKind != JsonValueKind.Object || !rule.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
                type.GetString() is not ("number" or "integer") || rule.TryGetProperty("enum", out _) ||
                !Number(rule, "minimum", out var minimum) || !Number(rule, "maximum", out var maximum) || minimum >= maximum ||
                !Number(arguments, property.Name, out var value)) continue;
            try
            {
                var integer = type.GetString() == "integer";
                if (integer) { minimum = Math.Max(minimum, int.MinValue); maximum = Math.Min(maximum, int.MaxValue); }
                decimal? exclusiveMin = null, exclusiveMax = null;
                if (rule.TryGetProperty("exclusiveMinimum", out _))
                {
                    if (!Number(rule, "exclusiveMinimum", out var bound)) continue;
                    exclusiveMin = bound; minimum = Math.Max(minimum, bound);
                }
                if (rule.TryGetProperty("exclusiveMaximum", out _))
                {
                    if (!Number(rule, "exclusiveMaximum", out var bound)) continue;
                    exclusiveMax = bound; maximum = Math.Min(maximum, bound);
                }
                var step = integer ? 1m : DecimalStep(Math.Max(Math.Max(Scale(minimum), Scale(maximum)), Scale(value)));
                if (rule.TryGetProperty("multipleOf", out _))
                {
                    if (!Number(rule, "multipleOf", out step) || step <= 0) continue;
                    if (integer) step = IntegralMultiple(step);
                }
                var first = decimal.Ceiling(minimum / step) * step;
                var last = decimal.Floor(maximum / step) * step;
                if (exclusiveMin is { } lower && first <= lower) first += step;
                if (exclusiveMax is { } upper && last >= upper) last -= step;
                var control = new ParameterControlItem(property.Name, property.Name, (double)first, (double)last, (double)step, (double)value);
                if (ParameterCardRegistry.ValidControls([control])) controls.Add(control);
            }
            catch (OverflowException)
            {
                // An unrepresentable schema remains available through its ordinary validated skill invocation.
            }
        }
        return controls.Count <= 32 ? controls : [];
    }

    private static bool Number(JsonElement obj, string name, out decimal value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out value);
    }
    private static int Scale(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0xff;
    private static decimal DecimalStep(int digits)
    {
        var step = 1m;
        for (var index = 0; index < digits; index++) step /= 10;
        return step;
    }
    private static decimal IntegralMultiple(decimal value)
    {
        var bits = decimal.GetBits(value);
        var numerator = (BigInteger)(uint)bits[0] | (BigInteger)(uint)bits[1] << 32 | (BigInteger)(uint)bits[2] << 64;
        var denominator = BigInteger.Pow(10, Scale(value));
        return (decimal)(numerator / BigInteger.GreatestCommonDivisor(numerator, denominator));
    }
}
