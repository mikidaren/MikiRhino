using MikiRhino.Tools.Toolkit.Engines;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Tests;

public sealed class SurfacePanelizationEngineTests
{
    [Theory]
    [InlineData(PanelPattern.Quad, 4, 4)]
    [InlineData(PanelPattern.Diagrid, 8, 3)]
    [InlineData(PanelPattern.Staggered, 5, 4)]
    [InlineData(PanelPattern.SpaceTruss, 4, 4)]
    public void GridsHaveExpectedPanelVerticesAndCoverDomain(PanelPattern pattern, int count, int vertexCount)
    {
        var result = SurfacePanelizationEngine.Generate(new(2,2,pattern), (u,v) => new(u,v,0));
        Assert.Equal(count, result.Panels.Count);
        Assert.All(result.Panels, p => Assert.Equal(vertexCount, p.VerticesM.Count));
        Assert.Equal(1, result.Panels.Sum(p => Area(p.VerticesM)), 10);
        Assert.Equal(0, result.Audit.WarpedPanels);
        if (pattern == PanelPattern.SpaceTruss) Assert.All(result.Panels, p => { Assert.Equal(4,p.Struts.Count); Assert.All(p.Struts,s => Assert.Equal(-.5,s.EndM.Z)); });
    }
    [Fact]
    public void HexagonsTileWithoutMissingBoundaryArea()
    {
        var result = SurfacePanelizationEngine.Generate(new(4,4,PanelPattern.Hexagonal), (u,v) => new(u,v,0));
        Assert.Contains(result.Panels,p => p.VerticesM.Count == 6);
        Assert.Equal(1,result.Panels.Sum(p => Area(p.VerticesM)),10);
        Assert.All(result.Panels, p => Assert.All(p.VerticesM,v => { Assert.InRange(v.X,0,1); Assert.InRange(v.Y,0,1); }));
    }
    [Fact]
    public void FrameHasConstantEdgeInsetAndRejectsCollapse()
    {
        var panel = SurfacePanelizationEngine.Generate(new(1,1,FrameOffsetM:.1),(u,v) => new(u,v)).Panels.Single();
        Assert.InRange((new PointM(.1,.1)-panel.FrameVerticesM[0]).Length,0,1e-12);
        Assert.InRange((new PointM(.9,.9)-panel.FrameVerticesM[2]).Length,0,1e-12);
        Assert.Throws<InvalidOperationException>(() => SurfacePanelizationEngine.Generate(new(1,1,FrameOffsetM:.6),(u,v) => new(u,v)));
    }
    [Fact]
    public void LeastSquaresDeviationIsMeasuredInMillimetresAndHudUsesMetres()
    {
        PointM[] flat = [new(0,0,2),new(1,0,2),new(1,1,2),new(0,1,2)];
        PointM[] twisted = [new(-1,-1,.01),new(1,-1,-.01),new(1,1,.01),new(-1,1,-.01)];
        var audit = SurfacePanelizationEngine.Audit([("flat",flat),("twisted",twisted)],5);
        Assert.Equal(1,audit.FlatPanels); Assert.Equal(1,audit.WarpedPanels); Assert.Equal(10,audit.MaxDeviationMm,8);
        Assert.Equal(MikiRhino.Host.Abstractions.HudSeverity.Error,audit.HudCallouts.Single().Severity);
        Assert.Equal(0,audit.HudCallouts.Single().AnchorM.Z); Assert.Contains("10 mm",audit.HudCallouts.Single().Label);
        Assert.Throws<InvalidOperationException>(() => SurfacePanelizationEngine.FitPlane([new(0,0),new(1,0),new(2,0)]));
    }
    [Fact]
    public void PanelCapIsEnforcedBeforeEvaluatingSurface()
    {
        var samples=0;
        Assert.Throws<InvalidOperationException>(() => SurfacePanelizationEngine.Generate(new(80,80),(u,v) => { samples++; return new(u,v); }));
        Assert.Equal(0,samples);
    }
    private static double Area(IReadOnlyList<PointM> polygon) => Enumerable.Range(0,polygon.Count).Sum(i => PointM.Cross(polygon[i],polygon[(i+1)%polygon.Count]).Z)/2;
}
