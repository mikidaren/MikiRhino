using MikiRhino.Tools.Toolkit.Engines;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Tests;

public sealed class ExplodedAxonEngineTests
{
    [Fact]
    public void LevelBucketsDoNotChainAndLeadersMatchDisplacements()
    {
        ExplosionPart[] parts = [new("c",new(0,0,.18)),new("a",new(0,0,0)),new("b",new(0,0,.09)),new("d",new(0,0,3))];
        var moves = ExplodedAxonEngine.Explode(parts,new(DistanceM:2,LevelToleranceM:.1));
        Assert.Equal(new[]{0d,0d,2d,4d},moves.Select(m => m.DisplacementM.Z));
        Assert.All(moves,m => Assert.Equal(m.DisplacementM,m.Leader.EndM-m.Leader.StartM));
        Assert.Equal(moves,ExplodedAxonEngine.Explode(parts.Reverse().ToArray(),new(DistanceM:2,LevelToleranceM:.1)));
    }
    [Theory]
    [InlineData(ExplosionGrouping.Layer)]
    [InlineData(ExplosionGrouping.Category)]
    public void GroupingAndTriaxialMovesAreDeterministic(ExplosionGrouping grouping)
    {
        var result=ExplodedAxonEngine.Explode([new("a",new(0,0,0),"A","A"),new("b",new(0,0,1),"B","B")],new(grouping,ExplosionDirection.Triaxial));
        Assert.Equal(new PointM(3,3,3),result[1].DisplacementM);
    }
    [Fact]
    public void MilitaryProjectionPreservesPlanBasisLengthsAndOrthogonality()
    {
        var camera=ExplodedAxonEngine.Camera(AxonPreset.Military,AxonQuadrant.Northeast,default,10);
        var direction=(camera.EyeM-camera.TargetM).Unit; var right=PointM.Cross(camera.Up,direction).Unit;
        PointM Project(PointM p)=>new(PointM.Dot(p,right)*camera.ViewScale.X,PointM.Dot(p,camera.Up)*camera.ViewScale.Y);
        var x=Project(new(1,0,0)); var y=Project(new(0,1,0)); var z=Project(new(0,0,1));
        Assert.Equal(1,x.Length,10); Assert.Equal(1,y.Length,10); Assert.Equal(0,PointM.Dot(x,y),10); Assert.Equal(1,z.Length,10);
        Assert.Equal(new PointM(1,1,1),ExplodedAxonEngine.Camera(AxonPreset.Isometric,AxonQuadrant.Northeast,default,10).ViewScale);
    }
    [Theory]
    [InlineData(AxonPreset.Isometric)]
    [InlineData(AxonPreset.Military)]
    [InlineData(AxonPreset.Dimetric)]
    public void CameraIsParallelWithOrthonormalUpAndCorrectElevation(AxonPreset preset)
    {
        var camera=ExplodedAxonEngine.Camera(preset,AxonQuadrant.Southeast,new(3,4,5),10);
        var direction=(camera.EyeM-camera.TargetM).Unit;
        Assert.True(camera.ParallelProjection); Assert.Equal(10,(camera.EyeM-camera.TargetM).Length,10);
        Assert.Equal(0,PointM.Dot(direction,camera.Up),10); Assert.Equal(1,camera.Up.Length,10);
        Assert.True(direction.X>0 && direction.Y<0 && direction.Z>0);
        if(preset==AxonPreset.Isometric) Assert.Equal(1/Math.Sqrt(3),direction.Z,10);
        if(preset==AxonPreset.Military) Assert.Equal(1/Math.Sqrt(2),direction.Z,10);
    }
}
