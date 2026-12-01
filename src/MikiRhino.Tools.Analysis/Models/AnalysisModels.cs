using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Analysis.Models;

// Positions and ray lengths are in metres, in a world east/north/up frame.
public sealed record AnalysisSamplePoint(string Id, CadPoint Position, Vector3D Normal);
public readonly record struct Vector3D(double X, double Y, double Z)
{
    public double Dot(Vector3D v) => X * v.X + Y * v.Y + Z * v.Z;
    public double Length => Math.Sqrt(Dot(this));
}
public readonly record struct SolarPosition(double AltitudeDeg, double AzimuthDeg, Vector3D DirectionEastNorthUp, bool IsAboveHorizon);
public readonly record struct AnalysisColor(byte R, byte G, byte B);
public sealed record AnalysisCallout(string PointId, CadPoint Position, string Label);
public interface IRayOccludeQuery
{
    bool IsOccluded(CadPoint origin, Vector3D unitDirection, double maxDistanceM);
    bool IsOccluded(AnalysisSamplePoint sample, Vector3D unitDirection, double maxDistanceM) =>
        IsOccluded(sample.Position, unitDirection, maxDistanceM);
}

public sealed record SolarAnalysisRequest(double LatitudeDeg, double LongitudeDeg, double UtcOffsetHours, int Month, int Day,
    int StartHour, int EndHour, int StepMinutes, double RequiredHours, IReadOnlyList<AnalysisSamplePoint> SamplePoints, int Year = 2024);
public sealed record SolarPointResult(string Id, double Hours, AnalysisColor Color);
public sealed record SolarAnalysisReport(double MinHours, double MeanHours, double MaxHours, double ComplianceRatePct,
    IReadOnlyList<SolarPointResult> PointResults, IReadOnlyList<AnalysisCallout> HudSuggestions);
public sealed record ViewQualityRequest(IReadOnlyList<AnalysisSamplePoint> SamplePoints, int RayCount = 32, IReadOnlyList<CadPoint>? TargetLandmarks = null);
public sealed record ViewPointResult(string Id, double SkyViewFactor, double HorizontalOpennessPct, double? LandmarkVisibilityPct, AnalysisColor Color);
public sealed record ViewQualityReport(double MeanSkyViewFactor, double MeanOpennessPct, double? MeanLandmarkPct,
    IReadOnlyList<ViewPointResult> PointResults, IReadOnlyList<AnalysisCallout> HudSuggestions);
