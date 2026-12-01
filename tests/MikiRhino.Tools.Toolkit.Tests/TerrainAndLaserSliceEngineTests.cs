using MikiRhino.Tools.Toolkit.Engines;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Tests;

public sealed class TerrainAndLaserSliceEngineTests
{
    [Fact]
    public void BowyerWatsonHasPositiveWindingEmptyCircumcirclesAndDeterministicGrid()
    {
        var points=(from y in Enumerable.Range(0,7) from x in Enumerable.Range(0,8) select new PointM(x,y,Math.Sin(x*.3)*Math.Cos(y*.3))).ToArray();
        var mesh=TerrainAndLaserSliceEngine.Triangulate(points);
        Assert.Equal(84,mesh.Triangles.Count); Assert.True(mesh.AreaM2>=42); Assert.InRange(mesh.MaxSlopeDegrees,0,90);
        foreach(var t in mesh.Triangles)
        {
            var a=mesh.VerticesM[t.A]; var b=mesh.VerticesM[t.B]; var c=mesh.VerticesM[t.C];
            Assert.True(PointM.Cross(b-a,c-a).Z>0);
            var d=2*((b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X));
            var bl=(b.X-a.X)*(b.X-a.X)+(b.Y-a.Y)*(b.Y-a.Y); var cl=(c.X-a.X)*(c.X-a.X)+(c.Y-a.Y)*(c.Y-a.Y);
            var cx=a.X+((c.Y-a.Y)*bl-(b.Y-a.Y)*cl)/d; var cy=a.Y+((b.X-a.X)*cl-(c.X-a.X)*bl)/d;
            var radius=(a.X-cx)*(a.X-cx)+(a.Y-cy)*(a.Y-cy);
            Assert.All(mesh.VerticesM,p=>Assert.True((p.X-cx)*(p.X-cx)+(p.Y-cy)*(p.Y-cy)>=radius-1e-8));
        }
        Assert.Equal(mesh.Triangles,TerrainAndLaserSliceEngine.Triangulate(points.Reverse().ToArray()).Triangles);
    }
    [Fact]
    public void TerrainRejectsDegeneraciesAmbiguousHeightsAndCap()
    {
        Assert.Throws<InvalidOperationException>(()=>TerrainAndLaserSliceEngine.Triangulate([new(0,0),new(1,0),new(2,0)]));
        Assert.Throws<InvalidOperationException>(()=>TerrainAndLaserSliceEngine.Triangulate([new(0,0),new(0,0,1),new(1,1)]));
        Assert.Throws<InvalidOperationException>(()=>TerrainAndLaserSliceEngine.Triangulate(Enumerable.Range(0,10001).Select(i=>new PointM(i,i%3)).ToArray()));
        var mesh=TerrainAndLaserSliceEngine.Triangulate([new(0,0),new(1,0),new(0,1),new(0,0)]); Assert.Equal(1,mesh.DuplicatePointsRemoved); Assert.Single(mesh.Triangles);
    }
    [Fact]
    public void SlicesUseRealTriangleIntersectionsScaleAndDisjointShelves()
    {
        var mesh=TerrainAndLaserSliceEngine.Triangulate([new(0,0,0),new(100,0,0),new(100,100,0),new(0,100,0),new(50,50,10)]);
        var result=TerrainAndLaserSliceEngine.Slice(mesh,new(0,8,500,2,240,240,2));
        Assert.Equal(1,result.ElevationStepM); Assert.Equal(9,result.Contours.Count); Assert.True(result.SheetCount>1);
        Assert.Equal(200,result.Contours[0].WidthMm,8); Assert.Equal(100,result.Contours[5].WidthMm,8);
        foreach(var contour in result.Contours)
        {
            Assert.All(contour.LoopsM,loop=>Assert.Equal(loop[0],loop[^1]));
            Assert.Equal(contour.ElevationM,contour.LoopsM[0][0].Z);
            Assert.InRange(contour.OffsetXmm+contour.WidthMm,0,240.000001); Assert.InRange(contour.OffsetYmm+contour.HeightMm,0,240.000001);
        }
        foreach(var group in result.Contours.GroupBy(c=>c.Sheet)) foreach(var a in group) foreach(var b in group.Where(c=>string.CompareOrdinal(c.Label,a.Label)>0))
            Assert.True(a.OffsetXmm+a.WidthMm<=b.OffsetXmm || b.OffsetXmm+b.WidthMm<=a.OffsetXmm || a.OffsetYmm+a.HeightMm<=b.OffsetYmm || b.OffsetYmm+b.HeightMm<=a.OffsetYmm);
        Assert.Throws<InvalidOperationException>(()=>TerrainAndLaserSliceEngine.Slice(mesh,new(0,8,500,3,100,100)));
    }
    [Fact]
    public void CoplanarTrianglesProduceOnlyOuterBoundary()
    {
        var mesh=TerrainAndLaserSliceEngine.Triangulate([new(0,0,2),new(10,0,2),new(10,10,2),new(0,10,2)]);
        var result=TerrainAndLaserSliceEngine.Slice(mesh,new(2,2)); Assert.Single(result.Contours); Assert.Single(result.Contours[0].LoopsM);
        Assert.Equal(5,result.Contours[0].LoopsM[0].Count);
    }
    [Fact]
    public void FullPointLimitProducesCompleteGridWithoutDroppedVertices()
    {
        var points=(from y in Enumerable.Range(0,100) from x in Enumerable.Range(0,100) select new PointM(x+1e9,y-1e9,Math.Sin(x*.02))).ToArray();
        var mesh=TerrainAndLaserSliceEngine.Triangulate(points);
        Assert.Equal(19602,mesh.Triangles.Count);
        Assert.Equal(10000,mesh.Triangles.SelectMany(t=>new[]{t.A,t.B,t.C}).Distinct().Count());
    }
    [Fact]
    public void CraterSlicePreservesHoleAndCancellationInterruptsLargeOperations()
    {
        var points=(from y in Enumerable.Range(0,3) from x in Enumerable.Range(0,3) select new PointM(x*10,y*10,x==1&&y==1 ? 0 : 2)).ToArray();
        var mesh=TerrainAndLaserSliceEngine.Triangulate(points);
        var slice=TerrainAndLaserSliceEngine.Slice(mesh,new(1,1)); Assert.Equal(2,slice.Contours.Single().LoopsM.Count);
        using var cts=new CancellationTokenSource(); cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>TerrainAndLaserSliceEngine.Triangulate(points,cancellationToken:cts.Token));
        Assert.Throws<OperationCanceledException>(()=>TerrainAndLaserSliceEngine.Slice(mesh,new(0,2),cancellationToken:cts.Token));
    }
    [Fact]
    public void FarOriginSlicesJoinSharedIntersectionsWithoutCracks()
    {
        var origin=new PointM(1e9,-1e9);
        var mesh=TerrainAndLaserSliceEngine.Triangulate(new[]{new PointM(0,0,0),new PointM(100,0,0),new PointM(100,100,0),new PointM(0,100,0),new PointM(50,50,10)}.Select(p=>p+origin).ToArray());
        var slices=TerrainAndLaserSliceEngine.Slice(mesh,new(.3,2.3));
        Assert.Equal(3,slices.Contours.Count); Assert.All(slices.Contours,c=>Assert.Single(c.LoopsM));
        Assert.Equal(194,slices.Contours[0].WidthMm,5);
    }
}
