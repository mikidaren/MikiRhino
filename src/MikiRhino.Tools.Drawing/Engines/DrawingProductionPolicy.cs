using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Engines;

public sealed record DrawingProductionPolicy(int Denominator, double ModelUnitsPerMm, double PageUnitsPerMm,
    bool LayoutAnnotationScaling, bool ModelAnnotationScaling, bool HatchScaling, double ModelHatchScale)
{
    public int Denominator { get; } = Denominator == 1 ? 1 : new DrawingScale(Denominator).Denominator;
    public double ModelUnitsPerPageUnit => Denominator * ModelUnitsPerMm / PageUnitsPerMm;
    public double AnnotationHeight => 2.5 * (LayoutAnnotationScaling ? PageUnitsPerMm : Denominator * ModelUnitsPerMm);
    // This per-object style override never changes the document's current style or its scaling switches.
    public double AnnotationModelScale => LayoutAnnotationScaling && ModelAnnotationScaling ? ModelUnitsPerPageUnit : 1;

    public double HatchLineSpacing()
    {
        // With no drawing scale requested, the promise is 3.175 mm in the model viewport.
        var value = Denominator == 1 ? 3.175 * ModelUnitsPerMm / (HatchScaling ? ModelHatchScale : 1) :
            3.175 * (HatchScaling ? PageUnitsPerMm : Denominator * ModelUnitsPerMm);
        if (!double.IsFinite(value) || value <= 0) throw DrawingI18n.Error("drawing.invalidScale");
        return value;
    }

    public static Guid? PochePlane(IEnumerable<Guid> effectiveIds, Func<Guid, bool> enabled)
    {
        var clips = effectiveIds.Distinct().ToArray();
        var poche = clips.Where(enabled).ToArray();
        if (poche.Length == 0) return null;
        if (clips.Length != 1) throw DrawingI18n.Error("drawing.multiplePochePlanes");
        return poche[0];
    }

    // Inclusive bounds also detect a zero-width witness line crossing the edge of an existing label.
    public static bool Intersects(PaperRectangle a, PaperRectangle b) =>
        a.X <= b.Right && b.X <= a.Right && a.Y <= b.Top && b.Y <= a.Top;
}
