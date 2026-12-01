using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing.Models;

/// <summary>Portable, right-handed section frames. Positive directions mean the positive omitted world axis.</summary>
public sealed record SectionCutPlane(CadPoint Origin, CadPoint XAxis, CadPoint YAxis, CadPoint Normal)
{
    /// <summary>A temporary up vector that keeps both the old and new camera frames valid between native setter calls.</summary>
    public static CadPoint CameraTransitionUp(CadPoint fromDirection, CadPoint toDirection)
    {
        static CadPoint Unit(CadPoint point)
        {
            var length = Math.Sqrt(point.X * point.X + point.Y * point.Y + point.Z * point.Z);
            if (!double.IsFinite(length) || length <= 0) throw DrawingI18n.Error("drawing.viewMissing");
            return new(point.X / length, point.Y / length, point.Z / length);
        }
        static double Dot(CadPoint a, CadPoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        var from = Unit(fromDirection);
        var to = Unit(toDirection);
        return new[] { new CadPoint(1, 0, 0), new CadPoint(0, 1, 0), new CadPoint(0, 0, 1) }
            .First(axis => Math.Abs(Dot(axis, from)) < 0.9 && Math.Abs(Dot(axis, to)) < 0.9);
    }

    public static SectionCutPlane Create(string plane, string direction, double positionMeters, double modelUnitsPerMeter)
    {
        if (direction is not ("positive" or "negative") || !double.IsFinite(positionMeters) ||
            !double.IsFinite(modelUnitsPerMeter) || modelUnitsPerMeter <= 0 || !double.IsFinite(positionMeters * modelUnitsPerMeter))
            throw DrawingI18n.Error("drawing.invalidExtent");
        var p = positionMeters * modelUnitsPerMeter;
        var basis = plane switch
        {
            "xy" => new SectionCutPlane(new(0, 0, p), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)),
            "xz" => new SectionCutPlane(new(0, p, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 1, 0)),
            "yz" => new SectionCutPlane(new(p, 0, 0), new(0, 1, 0), new(0, 0, 1), new(1, 0, 0)),
            _ => throw DrawingI18n.Error("drawing.invalidExtent")
        };
        return direction == "positive" ? basis : basis with
        {
            XAxis = new(-basis.XAxis.X, -basis.XAxis.Y, -basis.XAxis.Z),
            Normal = new(-basis.Normal.X, -basis.Normal.Y, -basis.Normal.Z)
        };
    }
}
