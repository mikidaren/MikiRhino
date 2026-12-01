using MikiRhino.Host.Abstractions;
using System.Text.Json.Serialization;
using System.Globalization;

namespace MikiRhino.Tools.Toolkit.Models;

/// <summary>All engine geometry is in metres. UV coordinates and sheet coordinates are explicitly separate.</summary>
public readonly record struct PointM(double X, double Y, double Z = 0)
{
    [JsonIgnore] public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    [JsonIgnore] public double Length => Math.Sqrt(Dot(this, this));
    [JsonIgnore] public PointM Unit => Length > 0 ? this / Length : default;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X:G17}, {Y:G17}, {Z:G17})");
    public static PointM operator +(PointM a, PointM b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static PointM operator -(PointM a, PointM b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static PointM operator *(PointM a, double b) => new(a.X * b, a.Y * b, a.Z * b);
    public static PointM operator /(PointM a, double b) => a * (1 / b);
    public static double Dot(PointM a, PointM b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static PointM Cross(PointM a, PointM b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static PointM Mean(IReadOnlyList<PointM> points) => points.Aggregate(default(PointM), (a, b) => a + b) / points.Count;
}
public sealed record SegmentM(PointM StartM, PointM EndM);
public enum PanelPattern { Quad, Diagrid, Hexagonal, Staggered, SpaceTruss }
public sealed record PanelizationRequest(int UCount, int VCount, PanelPattern Pattern = PanelPattern.Quad,
    double FrameOffsetM = 0, double TrussDepthM = .5, double MaxDeviationMm = 5);
public sealed record PanelPolygon(string Id, IReadOnlyList<PointM> VerticesM, IReadOnlyList<PointM> FrameVerticesM,
    IReadOnlyList<SegmentM> Struts, double DeviationMm);
public sealed record PlanarityAudit(int TotalPanels, int FlatPanels, int WarpedPanels, double MaxDeviationMm,
    IReadOnlyList<HudCallout> HudCallouts);
public sealed record PanelizationResult(IReadOnlyList<PanelPolygon> Panels, PlanarityAudit Audit);
public enum ExplosionGrouping { LevelZ, Layer, Category }
public enum ExplosionDirection { VerticalZ, Triaxial }
public sealed record ExplosionPart(string Id, PointM CenterM, string Layer = "", string Category = "");
public sealed record ExplosionRequest(ExplosionGrouping GroupBy = ExplosionGrouping.LevelZ,
    ExplosionDirection Direction = ExplosionDirection.VerticalZ, double DistanceM = 3, double LevelToleranceM = .1);
public sealed record ExplosionMove(string Id, string Group, PointM DisplacementM, SegmentM Leader);
public enum AxonPreset { Isometric, Military, Dimetric }
public enum AxonQuadrant { Northeast, Southeast, Southwest, Northwest }
public sealed record AxonCamera(PointM EyeM, PointM TargetM, PointM Up, PointM ViewScale, bool ParallelProjection = true);
public sealed record CurvePolyline(string Id, IReadOnlyList<PointM> VerticesM, bool Closed = false);
public sealed record CleanupResult(IReadOnlyList<CurvePolyline> Curves, int FlattenedCurves, int RemovedSegments, int ClosedCurves);
public sealed record BlockPart(string Id, string ShapeSignature, PointM OriginM);
public sealed record BlockGroup(string Signature, IReadOnlyList<BlockPart> Parts);
public sealed record BomPart(string Key, string Category, string Layer, string Level, string Material,
    double? LengthM = null, double? AreaM2 = null, double? VolumeM3 = null);
public sealed record BomRow(string Key, string Category, string Layer, string Level, string Material,
    int Count, double? LengthM, double? AreaM2, double? VolumeM3);
public readonly record struct Triangle(int A, int B, int C);
public sealed record TerrainMesh(IReadOnlyList<PointM> VerticesM, IReadOnlyList<Triangle> Triangles,
    double AreaM2, double MaxSlopeDegrees, int DuplicatePointsRemoved);
public sealed record LaserSliceRequest(double MinElevationM, double MaxElevationM, double ScaleDenominator = 500,
    double BoardThicknessMm = 2, double SheetWidthMm = 600, double SheetHeightMm = 400, double GapMm = 2);
public sealed record LaserContour(string Label, double ElevationM, IReadOnlyList<IReadOnlyList<PointM>> LoopsM,
    int Sheet, double OffsetXmm, double OffsetYmm, double WidthMm, double HeightMm, PointM SourceMinM);
public sealed record LaserSliceResult(double ElevationStepM, int SheetCount, IReadOnlyList<LaserContour> Contours);
