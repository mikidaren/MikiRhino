using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Tests;

public sealed class SheetLayoutPlannerTests
{
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 0, -1)]
    [InlineData(1, 1, 1)]
    public void CameraTransitionNeverMakesOldOrNewFrameCollinear(double x, double y, double z)
    {
        var up = SectionCutPlane.CameraTransitionUp(new(0, 0, -1), new(x, y, z));
        Assert.True(Math.Abs(up.Z) < 0.9);
        Assert.True(Math.Abs(up.X * x + up.Y * y + up.Z * z) / Math.Sqrt(x * x + y * y + z * z) < 0.9);
    }

    [Theory]
    [InlineData("xy", "positive", 0, 0, 1)]
    [InlineData("xy", "negative", 0, 0, -1)]
    [InlineData("xz", "positive", 0, 1, 0)]
    [InlineData("xz", "negative", 0, -1, 0)]
    [InlineData("yz", "positive", 1, 0, 0)]
    [InlineData("yz", "negative", -1, 0, 0)]
    public void SectionDirectionsAreRightHandedAndConvertMetres(string plane, string direction, double nx, double ny, double nz)
    {
        var basis = SectionCutPlane.Create(plane, direction, 2.5, 1000);
        Assert.Equal(new MikiRhino.Host.Abstractions.CadPoint(nx, ny, nz), basis.Normal);
        Assert.Equal(new MikiRhino.Host.Abstractions.CadPoint(Math.Abs(nx) * 2500, Math.Abs(ny) * 2500, Math.Abs(nz) * 2500), basis.Origin);
        Assert.Equal(nx, basis.XAxis.Y * basis.YAxis.Z - basis.XAxis.Z * basis.YAxis.Y);
        Assert.Equal(ny, basis.XAxis.Z * basis.YAxis.X - basis.XAxis.X * basis.YAxis.Z);
        Assert.Equal(nz, basis.XAxis.X * basis.YAxis.Y - basis.XAxis.Y * basis.YAxis.X);
    }

    [Theory]
    [InlineData(PaperFormat.A3, 420, 297)]
    [InlineData(PaperFormat.A2, 594, 420)]
    [InlineData(PaperFormat.A1, 841, 594)]
    [InlineData(PaperFormat.A0, 1189, 841)]
    [InlineData(PaperFormat.ArchD, 914.4, 609.6)]
    [InlineData(PaperFormat.Letter, 279.4, 215.9)]
    public void PaperDimensionsHaveCorrectOrientation(PaperFormat format, double width, double height)
    {
        Assert.Equal(new PaperSize(width, height), PaperFormats.Size(format));
        Assert.Equal(new PaperSize(height, width), PaperFormats.Size(format, PaperOrientation.Portrait));
    }

    [Theory]
    [InlineData("mm", 1000)]
    [InlineData("cm", 100)]
    [InlineData("m", 1)]
    [InlineData("ft", 3.280839895013123)]
    public void PhysicalScaleIsIndependentOfModelUnits(string units, double modelLength)
    {
        Assert.Equal(20, new DrawingScale(50).ToPaperMillimeters(modelLength, units), 8);
        var plan = SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape,
            [new("Plan", modelLength * 20, modelLength * 10)], units);
        Assert.Equal(50, Assert.Single(plan.Details).Scale.Denominator);
        Assert.Equal(400, plan.Details[0].DrawingBounds.Width, 8);
    }

    [Theory]
    [InlineData(7000, 20)]
    [InlineData(10000, 50)]
    [InlineData(25000, 100)]
    [InlineData(50000, 200)]
    [InlineData(100000, 500)]
    public void SelectsLargestFittingStandardScale(double width, int expected)
    {
        var plan = SheetLayoutPlanner.Plan(PaperFormat.A3, PaperOrientation.Landscape, [new("Plan", width, 1000)], "mm");
        Assert.Equal(expected, Assert.Single(plan.Details).Scale.Denominator);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void PackedViewsStayInsideMarginsAndNeverOverlapDetailsOrTitleblock(int count)
    {
        var plan = SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape,
            Enumerable.Range(1, count).Select(i => new DrawingViewExtent($"View {i}", 20 + i, 10 + i)).ToArray(), "m");
        var usable = new PaperRectangle(15, 15, 841 - 30, 594 - 30);
        Assert.Equal(count, plan.Details.Count);
        foreach (var detail in plan.Details)
        {
            Assert.True(usable.Contains(detail.Bounds));
            Assert.True(detail.Bounds.Contains(detail.DrawingBounds));
            Assert.False(detail.Bounds.Overlaps(plan.Titleblock));
            foreach (var other in plan.Details.Where(d => d.ViewName != detail.ViewName)) Assert.False(detail.Bounds.Overlaps(other.Bounds));
        }
        Assert.Single(plan.Details.Select(d => d.Scale).Distinct());
    }

    [Fact]
    public void ExplicitScaleIsPreservedOrRejectedWithoutSilentlyChangingIt()
    {
        var view = new DrawingViewExtent("Plan", 20, 10);
        Assert.Equal(100, SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [view], "m", 100).Details[0].Scale.Denominator);
        Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [view], "m", 20));
        Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A3, PaperOrientation.Landscape, [new("Plan", 1000, 1000)], "m"));
    }

    [Fact]
    public void InvalidInputsFailBeforePacking()
    {
        Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [], "m"));
        Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [new("A", 1, 1), new("a", 2, 2)], "m"));
        foreach (var value in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.MaxValue })
            Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [new("Plan", value, 10)], "m"));
        Assert.Throws<InvalidOperationException>(() => new DrawingScale(75));
        Assert.Throws<InvalidOperationException>(() => DrawingScale.MillimetersPerUnit("None"));
        Assert.Throws<InvalidOperationException>(() => SheetLayoutPlanner.Plan(PaperFormat.A1, PaperOrientation.Landscape, [new("Plan", 1, 1)], "m", marginMillimeters: 1000));
    }
}
