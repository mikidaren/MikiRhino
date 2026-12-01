using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing.Models;

public enum PaperFormat { A3, A2, A1, A0, ArchD, Letter }
public enum PaperOrientation { Landscape, Portrait }
public readonly record struct PaperSize(double WidthMillimeters, double HeightMillimeters);

public static class PaperFormats
{
    public static PaperSize Size(PaperFormat format, PaperOrientation orientation = PaperOrientation.Landscape)
    {
        var size = format switch
        {
            PaperFormat.A3 => new PaperSize(420, 297),
            PaperFormat.A2 => new PaperSize(594, 420),
            PaperFormat.A1 => new PaperSize(841, 594),
            PaperFormat.A0 => new PaperSize(1189, 841),
            PaperFormat.ArchD => new PaperSize(914.4, 609.6),
            PaperFormat.Letter => new PaperSize(279.4, 215.9),
            _ => throw DrawingI18n.Error("drawing.invalidPaper")
        };
        return orientation switch
        {
            PaperOrientation.Landscape => size,
            PaperOrientation.Portrait => new(size.HeightMillimeters, size.WidthMillimeters),
            _ => throw DrawingI18n.Error("drawing.invalidPaper")
        };
    }
}
