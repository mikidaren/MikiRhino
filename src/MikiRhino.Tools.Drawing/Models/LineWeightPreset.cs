namespace MikiRhino.Tools.Drawing.Models;

public enum LineWeightPreset { Cut, Visible, Hidden, Silhouette, Centerline, Annotation }
public readonly record struct RgbColor(byte Red, byte Green, byte Blue);
public sealed record LineStyle(LineWeightPreset Role, string LayerPath, double PrintWidthMillimeters,
    RgbColor Color, string LinetypeName);
