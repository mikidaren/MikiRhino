namespace MikiRhino.Tools.Drawing.Models;

public readonly record struct Point2D(double X, double Y);
public sealed record SectionPochePlan(IReadOnlyList<Point2D> OuterLoop, IReadOnlyList<IReadOnlyList<Point2D>> InnerHoleLoops,
    string PatternName, double PatternScale, string LayerName = "Drawing::Section::Poche");

public enum DimensionEdge { Top, Bottom, Left, Right }
/// <summary>Model-space metres. Extension origins and dimension-line position are separate.</summary>
public sealed record DimensionChainPlan(int Tier, Point2D Start, Point2D End, Point2D LinePoint, string Label, double TextHeightM, bool ShareStartExtension);
public sealed record ElevationMarkerPlan(double LevelM, string Label, string DatumLabel, Point2D Point, double TextHeightM);
public sealed record DimensionPlans(IReadOnlyList<DimensionChainPlan> Dimensions, IReadOnlyList<ElevationMarkerPlan> Elevations);

/// <summary>Page-space millimetres. ScaleLengthM is the physical distance represented by the bar.</summary>
public sealed record TitleblockPlan(PaperRectangle OuterBorder, PaperRectangle InnerFrame, IReadOnlyDictionary<string, PaperRectangle> Cells,
    IReadOnlyList<Point2D> NorthArrow, IReadOnlyList<Point2D> ScaleBar, double ScaleLengthM);
