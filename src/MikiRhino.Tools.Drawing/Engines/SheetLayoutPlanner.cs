using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

/// <summary>Searches every rectangular grid for up to four views, then chooses the largest common fitting standard scale.</summary>
public static class SheetLayoutPlanner
{
    public static SheetCompositionPlan Plan(PaperFormat format, PaperOrientation orientation,
        IReadOnlyList<DrawingViewExtent> views, string modelUnits, int? scaleDenominator = null,
        double marginMillimeters = 15, double titleblockHeightMillimeters = 35, double gapMillimeters = 10) =>
        Plan(format, orientation, views, DrawingScale.MillimetersPerUnit(modelUnits), scaleDenominator,
            marginMillimeters, titleblockHeightMillimeters, gapMillimeters);

    public static SheetCompositionPlan Plan(PaperFormat format, PaperOrientation orientation,
        IReadOnlyList<DrawingViewExtent> views, double millimetersPerModelUnit, int? scaleDenominator = null,
        double marginMillimeters = 15, double titleblockHeightMillimeters = 35, double gapMillimeters = 10)
    {
        const double padding = 5;
        if (views.Count is < 1 or > 4 || views.Select(v => v.ViewName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != views.Count ||
            views.Any(v => !double.IsFinite(v.Width) || !double.IsFinite(v.Height) || v.Width <= 0 || v.Height <= 0) ||
            !double.IsFinite(millimetersPerModelUnit) || millimetersPerModelUnit <= 0 ||
            new[] { marginMillimeters, titleblockHeightMillimeters, gapMillimeters }.Any(n => !double.IsFinite(n) || n <= 0))
            throw DrawingI18n.Error("drawing.invalidExtent");
        foreach (var view in views) LineStyleTable.ValidateViewName(view.ViewName);
        if (scaleDenominator.HasValue) _ = new DrawingScale(scaleDenominator.Value);
        var size = PaperFormats.Size(format, orientation);
        var width = size.WidthMillimeters - 2 * marginMillimeters;
        var bottom = marginMillimeters + titleblockHeightMillimeters + gapMillimeters;
        var height = size.HeightMillimeters - marginMillimeters - bottom;
        var candidates = new List<(int Scale, double Required, int Columns, double Width, double Height)>();
        for (var columns = 1; columns <= views.Count; columns++)
        {
            var rows = (views.Count + columns - 1) / columns;
            var cellWidth = (width - (columns - 1) * gapMillimeters) / columns;
            var cellHeight = (height - (rows - 1) * gapMillimeters) / rows;
            if (cellWidth <= 2 * padding || cellHeight <= 2 * padding) continue;
            var required = views.Max(v => Math.Max(v.Width * millimetersPerModelUnit / (cellWidth - 2 * padding),
                v.Height * millimetersPerModelUnit / (cellHeight - 2 * padding)));
            foreach (var denominator in scaleDenominator.HasValue ? new[] { scaleDenominator.Value } : DrawingScale.StandardDenominators)
                if (double.IsFinite(required) && required <= denominator + 1e-10)
                { candidates.Add((denominator, required, columns, cellWidth, cellHeight)); break; }
        }
        if (candidates.Count == 0) throw DrawingI18n.Error("drawing.doesNotFit");
        var best = candidates.OrderBy(c => c.Scale).ThenBy(c => c.Required).ThenBy(c => c.Columns).First();
        var scale = new DrawingScale(best.Scale);
        var placements = views.Select((view, index) =>
        {
            var bounds = new PaperRectangle(marginMillimeters + (index % best.Columns) * (best.Width + gapMillimeters),
                bottom + (index / best.Columns) * (best.Height + gapMillimeters), best.Width, best.Height);
            var drawnWidth = scale.ToPaperMillimeters(view.Width, millimetersPerModelUnit);
            var drawnHeight = scale.ToPaperMillimeters(view.Height, millimetersPerModelUnit);
            return new DetailPlacement(view.ViewName, bounds,
                new(bounds.X + (bounds.Width - drawnWidth) / 2, bounds.Y + (bounds.Height - drawnHeight) / 2, drawnWidth, drawnHeight), scale);
        }).ToArray();
        return new(format, orientation, size, marginMillimeters,
            new(marginMillimeters, marginMillimeters, width, titleblockHeightMillimeters), Array.AsReadOnly(placements));
    }
}
