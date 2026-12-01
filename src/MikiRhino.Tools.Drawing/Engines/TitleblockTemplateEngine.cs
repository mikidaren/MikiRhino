using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

public static class TitleblockTemplateEngine
{
    public static TitleblockPlan Plan(PaperFormat preset, PaperOrientation orientation, DrawingScale scale)
    {
        if (preset is not (PaperFormat.A3 or PaperFormat.A1 or PaperFormat.ArchD)) throw DrawingI18n.Error("drawing.invalidPaper");
        _ = new DrawingScale(scale.Denominator);
        var size = PaperFormats.Size(preset, orientation);
        var border = new PaperRectangle(5, 5, size.WidthMillimeters - 10, size.HeightMillimeters - 10);
        var frame = new PaperRectangle(15, 15, size.WidthMillimeters - 30, size.HeightMillimeters - 30);
        var names = new[] { "Project", "DrawingTitle", "SheetNumber", "Scale", "Date", "Revision" };
        var cells = new Dictionary<string, PaperRectangle>();
        var width = Math.Floor((frame.Width - 80) / 3);
        for (var i = 0; i < names.Length; i++)
        {
            var x = frame.X + 80 + (i % 3) * width;
            cells.Add(names[i], new(x, frame.Y + (1 - i / 3) * 17.5, i % 3 == 2 ? frame.Right - x : width, 17.5));
        }
        Point2D[] north = [new(23, 28), new(27, 44), new(31, 28), new(27, 32), new(23, 28)];
        Point2D[] bar = [new(38, 22), new(38, 25), new(58, 25), new(58, 22), new(78, 22), new(78, 25)];
        if (!border.Contains(frame) || cells.Values.Any(cell => !frame.Contains(cell)) ||
            north.Concat(bar).Any(p => !frame.Contains(new(p.X, p.Y, 0, 0)))) throw DrawingI18n.Error("drawing.invalidPaper");
        return new(border, frame, cells, north, bar, 40 * scale.Denominator / 1000.0);
    }
}
