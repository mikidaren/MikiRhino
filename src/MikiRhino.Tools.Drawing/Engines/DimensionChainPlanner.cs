using System.Globalization;
using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

public static class DimensionChainPlanner
{
    public static DimensionPlans Plan(double widthM, double heightM, IReadOnlyList<double> coordinatesM, DimensionEdge edge,
        int scaleDenominator, IReadOnlyList<double>? levelsM = null, string datumLabel = "", double datumHeightM = 0)
    {
        var textHeight = new DrawingScale(scaleDenominator).Denominator * 2.5 / 1000;
        var horizontal = edge is DimensionEdge.Top or DimensionEdge.Bottom;
        var span = horizontal ? widthM : heightM;
        if (!Enum.IsDefined(edge) || !double.IsFinite(widthM) || !double.IsFinite(heightM) || widthM <= 0 || heightM <= 0 ||
            coordinatesM.Count is < 2 or > 128 || coordinatesM.Any(n => !double.IsFinite(n) || n < 0 || n > span + 1e-9) ||
            !double.IsFinite(datumHeightM) || datumLabel.Length > 64 || datumLabel.Any(char.IsControl)) throw Invalid();
        var origin = edge switch { DimensionEdge.Top => heightM, DimensionEdge.Right => widthM, _ => 0 };
        var sign = edge is DimensionEdge.Top or DimensionEdge.Right ? 1 : -1;
        Point2D Point(double coordinate, double offset) => horizontal ? new(coordinate, origin + sign * offset) : new(origin + sign * offset, coordinate);
        var plans = new List<DimensionChainPlan>();
        void Add(int tier, double a, double b)
        {
            var length = b - a;
            var label = length.ToString("0.########", CultureInfo.InvariantCulture) + " m";
            if (length < (label.Length + 3) * textHeight) throw Invalid();
            var line = tier * 4 * textHeight;
            // Overall extensions begin beyond the first tier. Adjacent segments share only their boundary witness.
            plans.Add(new(tier, Point(a, tier == 1 ? 0 : 5 * textHeight), Point(b, tier == 1 ? 0 : 5 * textHeight),
                Point((a + b) / 2, line), label, textHeight, tier == 1 && plans.Count > 0));
        }
        for (var i = 1; i < coordinatesM.Count; i++) Add(1, coordinatesM[i - 1], coordinatesM[i]);
        Add(2, coordinatesM[0], coordinatesM[^1]);
        if (levelsM?.Count > 64) throw Invalid();
        var elevations = new List<ElevationMarkerPlan>();
        foreach (var level in (levelsM ?? []).Order())
        {
            var y = level - datumHeightM;
            if (!double.IsFinite(y) || y < 0 || y > heightM || elevations.Count > 0 && level - elevations[^1].LevelM < 3 * textHeight) throw Invalid();
            var rounded = Math.Round(level, 3, MidpointRounding.AwayFromZero);
            var label = rounded == 0 ? "±0.000" : rounded.ToString("+0.000;-0.000", CultureInfo.InvariantCulture);
            var x = edge == DimensionEdge.Right ? -textHeight * (datumLabel.Length + label.Length + 9) : widthM + 4 * textHeight;
            elevations.Add(new(level, label, datumLabel, new(x, y), textHeight));
        }
        return new(plans, elevations);
    }
    private static InvalidOperationException Invalid() => DrawingI18n.Error("drawing.dimensionFit");
}
