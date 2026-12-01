using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

public static class LineStyleTable
{
    public static string ValidateViewName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name != name.Trim() ||
            name.Any(c => char.IsControl(c) || "::/\\<>\"|?*".Contains(c)))
            throw DrawingI18n.Error("drawing.invalidName");
        return name;
    }

    public static LineStyle Resolve(string viewName, LineWeightPreset role)
    {
        ValidateViewName(viewName);
        var (width, color, linetype) = role switch
        {
            LineWeightPreset.Cut => (0.70, new RgbColor(0, 0, 0), "Continuous"),
            LineWeightPreset.Visible => (0.35, new RgbColor(0, 0, 0), "Continuous"),
            LineWeightPreset.Hidden => (0.18, new RgbColor(100, 100, 100), "Dashed"),
            LineWeightPreset.Silhouette => (0.50, new RgbColor(0, 0, 0), "Continuous"),
            LineWeightPreset.Centerline => (0.18, new RgbColor(100, 100, 100), "Center"),
            LineWeightPreset.Annotation => (0.25, new RgbColor(0, 0, 0), "Continuous"),
            _ => throw DrawingI18n.Error("drawing.invalidStyle")
        };
        return new(role, $"Drawing::{viewName}::{role}", width, color, linetype);
    }
}
