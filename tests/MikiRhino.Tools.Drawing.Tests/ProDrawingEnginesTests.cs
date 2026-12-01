using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Tests;

public sealed class ProDrawingEnginesTests
{
    private static Point2D[] Ring(double a, double b) => [new(a, a), new(a, b), new(b, b), new(b, a), new(a, a)];

    [Fact]
    public void GroupsCourtyardIslandAndSeparateBuildingIndependentlyOfOrderOrWinding()
    {
        var plans = SectionPochePlanner.Plan([Ring(3, 7), Ring(12, 14), Ring(0, 10), Ring(2, 8).Reverse().ToArray(), Ring(4, 6)], "ANSI31", 2);
        Assert.Equal(3, plans.Count);
        Assert.Equal(Ring(2, 8).Reverse(), Assert.Single(plans.Single(p => p.OuterLoop[0].X == 0).InnerHoleLoops));
        Assert.Equal(Ring(4, 6), Assert.Single(plans.Single(p => p.OuterLoop[0].X == 3).InnerHoleLoops));
        Assert.Empty(plans.Single(p => p.OuterLoop[0].X == 12).InnerHoleLoops);
        Assert.All(plans, p => { Assert.Equal("Drawing::Section::Poche", p.LayerName); Assert.Equal(2, p.PatternScale); Assert.Equal("ANSI31", p.PatternName); });
    }

    [Fact]
    public void OnlyGenuineVoidBoundariesSeparateMaterialInTheUnion()
    {
        IReadOnlyList<Point2D>[] rings = [Ring(0, 10), Ring(2, 8), Ring(3, 7)];
        var pierced = Assert.Single(SectionPochePlanner.Plan(rings[..2], [0, 0]));
        Assert.Single(pierced.InnerHoleLoops);
        var embedded = Assert.Single(SectionPochePlanner.Plan(rings[..2], [0, 1]));
        Assert.Empty(embedded.InnerHoleLoops);
        var shaftWithColumn = SectionPochePlanner.Plan(rings, [0, 0, 1]);
        Assert.Equal(2, shaftWithColumn.Count);
        Assert.Single(shaftWithColumn.Single(p => p.OuterLoop[0].X == 0).InnerHoleLoops);
        Assert.Empty(shaftWithColumn.Single(p => p.OuterLoop[0].X == 3).InnerHoleLoops);
        Assert.Throws<InvalidOperationException>(() => SectionPochePlanner.Plan([Ring(0, 10), Ring(8, 12)], [0, 1]));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void AnnotationsAndLineHatchesHavePhysicalPaperSizesInMixedUnits(bool layoutAnnotations, bool modelAnnotations, bool hatchScaling)
    {
        const double modelUnitsPerMm = 0.001; // metre model / inch layout
        const double pageUnitsPerMm = 1.0 / 25.4;
        var sizing = new DrawingProductionPolicy(100, modelUnitsPerMm, pageUnitsPerMm, layoutAnnotations, modelAnnotations, hatchScaling, 3);
        var detailScale = layoutAnnotations ? sizing.ModelUnitsPerPageUnit : 1;
        Assert.Equal(2.5, sizing.AnnotationHeight * detailScale / (100 * modelUnitsPerMm), 8);
        if (modelAnnotations) Assert.Equal(0.25, sizing.AnnotationHeight * sizing.AnnotationModelScale, 8);
        Assert.Equal(3.175, sizing.HatchLineSpacing() / (hatchScaling ? pageUnitsPerMm : 100 * modelUnitsPerMm), 8);
        var unscaled = new DrawingProductionPolicy(1, modelUnitsPerMm, pageUnitsPerMm, false, false, hatchScaling, 3);
        Assert.Equal(0.003175, unscaled.HatchLineSpacing() * (hatchScaling ? 3 : 1), 12);
        Assert.Equal(1, Assert.Single(SectionPochePlanner.Plan([Ring(0, 10)], [1])).PatternScale);
        Assert.Throws<InvalidOperationException>(() => new DrawingProductionPolicy(75, modelUnitsPerMm, pageUnitsPerMm, false, false, false, 1));
        Assert.Throws<InvalidOperationException>(() => new DrawingProductionPolicy(1, modelUnitsPerMm, pageUnitsPerMm, false, false, true, 0).HatchLineSpacing());
    }

    [Fact]
    public void SequentialRightChainWouldCrossPriorTopElevationLabel()
    {
        var marker = Assert.Single(DimensionChainPlanner.Plan(12, 12, [0, 6, 12], DimensionEdge.Top, 100, [3]).Elevations);
        var h = marker.TextHeightM;
        var label = new PaperRectangle(marker.Point.X + 3 * h, marker.Point.Y, marker.Label.Length * h, h);
        var total = DimensionChainPlanner.Plan(12, 12, [0, 3, 12], DimensionEdge.Right, 100).Dimensions[^1];
        var line = new PaperRectangle(total.LinePoint.X, total.Start.Y, 0, total.End.Y - total.Start.Y);
        Assert.True(DrawingProductionPolicy.Intersects(line, label));
        Assert.False(DrawingProductionPolicy.Intersects(line with { X = label.Right + h }, label));
    }

    [Fact]
    public void UsesNamedOrExplicitPocheAndRefusesAmbiguousSecondClip()
    {
        var poche = Guid.NewGuid(); var other = Guid.NewGuid();
        Assert.Equal(poche, DrawingProductionPolicy.PochePlane([poche], id => id == poche));
        Assert.Equal(poche, DrawingProductionPolicy.PochePlane([poche, poche], id => id == poche));
        Assert.Null(DrawingProductionPolicy.PochePlane([other], id => id == poche));
        Assert.Throws<InvalidOperationException>(() => DrawingProductionPolicy.PochePlane([other, poche], id => id == poche));
    }

    [Fact]
    public void RejectsOpenTouchingOverlappingSelfIntersectingAndNonfiniteBoundaries()
    {
        var a = Ring(0, 10);
        IReadOnlyList<Point2D>[] bad = [a[..^1], [a[0], a[2], a[1], a[3], a[0]], [a[0], a[1], a[1], a[0]],
            [a[0], new(double.NaN, 1), a[2], a[0]]];
        foreach (var ring in bad) Assert.Throws<InvalidOperationException>(() => SectionPochePlanner.Plan([ring]));
        foreach (var ring in new[] { a, Ring(10, 12), Ring(5, 12) })
            Assert.Throws<InvalidOperationException>(() => SectionPochePlanner.Plan([a, ring]));
    }

    [Theory]
    [InlineData(DimensionEdge.Top)] [InlineData(DimensionEdge.Bottom)] [InlineData(DimensionEdge.Left)] [InlineData(DimensionEdge.Right)]
    public void SeparatesOrthogonalTiersAndPlacesSignedLevelsAtDatum(DimensionEdge edge)
    {
        var plan = DimensionChainPlanner.Plan(12, 12, [0, 4.2, 12], edge, 100, [-1, 0, 4.2], "Level", -1);
        var dims = plan.Dimensions;
        Assert.Equal(new[] { "4.2 m", "7.8 m", "12 m" }, dims.Select(d => d.Label));
        double Perpendicular(Point2D p) => edge is DimensionEdge.Top or DimensionEdge.Bottom ? p.Y : p.X;
        Assert.True(Math.Abs(Perpendicular(dims[0].LinePoint) - Perpendicular(dims[2].LinePoint)) >= dims[0].TextHeightM * 3);
        Assert.NotEqual(Perpendicular(dims[0].Start), Perpendicular(dims[2].Start));
        Assert.Equal(new[] { "-1.000", "±0.000", "+4.200" }, plan.Elevations.Select(x => x.Label));
        Assert.Equal(5.2, plan.Elevations[^1].Point.Y);
        Assert.Throws<InvalidOperationException>(() => DimensionChainPlanner.Plan(12, 12, [0, .12, 12], edge, 100));
        Assert.Throws<InvalidOperationException>(() => DimensionChainPlanner.Plan(12, 12, [0, 12], edge, 100, [0, .01]));
    }

    [Theory]
    [InlineData(PaperFormat.A3, 420, 297)] [InlineData(PaperFormat.A1, 841, 594)] [InlineData(PaperFormat.ArchD, 914.4, 609.6)]
    public void BothOrientationsContainAllNonoverlappingCellsAndExactScale(PaperFormat preset, double w, double h)
    {
        foreach (var orientation in Enum.GetValues<PaperOrientation>())
        {
            var plan = TitleblockTemplateEngine.Plan(preset, orientation, new(50));
            var page = orientation == PaperOrientation.Landscape ? new PaperRectangle(0, 0, w, h) : new(0, 0, h, w);
            Assert.True(page.Contains(plan.OuterBorder) && plan.OuterBorder.Contains(plan.InnerFrame));
            Assert.Equal(6, plan.Cells.Count);
            Assert.All(plan.Cells, cell => {
                Assert.True(plan.InnerFrame.Contains(cell.Value));
                Assert.DoesNotContain(plan.Cells, other => other.Key != cell.Key && other.Value.Overlaps(cell.Value));
            });
            Assert.All(plan.ScaleBar.Concat(plan.NorthArrow), p => Assert.True(plan.InnerFrame.Contains(new(p.X, p.Y, 0, 0))));
            Assert.Equal(plan.ScaleLengthM, (plan.ScaleBar[^1].X - plan.ScaleBar[0].X) * 50 / 1000);
        }
    }
}
