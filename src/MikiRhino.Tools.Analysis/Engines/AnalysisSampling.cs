using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Engines;

internal static class AnalysisSampling
{
    internal static bool ValidName(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 64 &&
        !id.Any(char.IsControl) && id is not ("__proto__" or "prototype" or "constructor");
    internal static bool Valid(CadPoint? p) => p is not null && Within(p.X) && Within(p.Y) && Within(p.Z);
    internal static bool Within(double value) => Math.Abs(value) <= 1e12;
    internal static void Validate(IReadOnlyList<AnalysisSamplePoint> points, string locale)
    {
        if (points is not { Count: >= 1 and <= 2500 }) throw AnalysisI18n.Error("analysis.invalid", locale);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in points)
            if (p is null || !ValidName(p.Id) || !ids.Add(p.Id) || !Valid(p.Position) ||
                p.Normal.Length is not (> 0 and <= 1e12)) throw AnalysisI18n.Error("analysis.invalid", locale);
    }
    private static readonly AnalysisColor[] Ramp = [new(68,1,84), new(59,82,139), new(33,145,140), new(94,201,98), new(253,231,37)];
    internal static AnalysisColor Color(double fraction)
    {
        var position = Math.Clamp(fraction, 0, 1) * (Ramp.Length - 1);
        var index = Math.Min((int)position, Ramp.Length - 2);
        var t = position - index;
        byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        var a = Ramp[index]; var b = Ramp[index + 1];
        return new(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
    }
}
