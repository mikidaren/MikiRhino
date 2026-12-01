using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing.Models;

/// <summary>A physical 1:N scale; model and paper units are never assumed equal.</summary>
public readonly record struct DrawingScale
{
    public int Denominator { get; }
    public static IReadOnlyList<int> StandardDenominators { get; } = Array.AsReadOnly(new[] { 20, 50, 100, 200, 500 });

    public DrawingScale(int denominator)
    {
        if (!StandardDenominators.Contains(denominator)) throw DrawingI18n.Error("drawing.invalidScale");
        Denominator = denominator;
    }

    public double ToPaperMillimeters(double modelLength, string modelUnits) =>
        ToPaperMillimeters(modelLength, MillimetersPerUnit(modelUnits));

    public double ToPaperMillimeters(double modelLength, double millimetersPerModelUnit)
    {
        if (Denominator <= 0 || !double.IsFinite(modelLength) || modelLength < 0 ||
            !double.IsFinite(millimetersPerModelUnit) || millimetersPerModelUnit <= 0)
            throw DrawingI18n.Error("drawing.invalidExtent");
        var result = modelLength * millimetersPerModelUnit / Denominator;
        return double.IsFinite(result) ? result : throw DrawingI18n.Error("drawing.invalidExtent");
    }

    public static double MillimetersPerUnit(string units) => units.Trim().ToLowerInvariant() switch
    {
        "mm" or "millimeters" or "millimetres" => 1,
        "cm" or "centimeters" or "centimetres" => 10,
        "m" or "meters" or "metres" => 1000,
        "ft" or "feet" => 304.8,
        "in" or "inches" => 25.4,
        _ => throw DrawingI18n.Error("drawing.invalidUnits")
    };

    public override string ToString() => $"1:{Denominator}";
}
