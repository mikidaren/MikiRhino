using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Models;
using static MikiRhino.OpenBim.Engines.PolygonGeometry2D;

namespace MikiRhino.OpenBim.Tests;
public class PolygonGeometry2DTests
{
    internal static Point2[] Box(double x, double y, double w, double h) => [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
    private static Point2[] L => [new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 4), new(0, 4)];
    [Fact]
    public void ConcaveShoelaceAndPointClassification()
    {
        Assert.Equal(7, Area(L));
        Assert.Equal(7, Area(L.Reverse().ToArray()));
        Assert.Equal(20, Area(Box(1, 1, 4, 5)));
        Assert.True(PointInPolygon(new(0.5, 3), L));
        Assert.False(PointInPolygon(new(2, 2), L));
        Assert.True(PointInPolygon(new(-1e-9, 2), L));
        Assert.False(PointInPolygon(new(-1e-6, 2), L));
    }
    [Fact]
    public void SharedBoundaryHasZeroAreaAndCrossingStripsHavePositiveArea()
    {
        Assert.Equal(0, OverlapArea(L, Box(1, 1, 1, 1)), 9);
        Assert.Equal(7, OverlapArea(L, L), 9);
        Assert.Equal(1, OverlapArea(Box(0, 1, 3, 1), Box(1, 0, 1, 3)), 9);
        Assert.Equal(2, OverlapArea(L, Box(0, 2, 2, 2)), 9);
    }
    [Fact]
    public void RejectsFoldedEdgesAndCrossedRings()
    {
        Assert.True(IsSimple(L));
        Assert.False(IsSimple([new(0, 0), new(2, 0), new(1, 0), new(1, 2)]));
        Assert.False(IsSimple([new(0, 0), new(3, 2), new(0, 3), new(2, 0)]));
        Assert.Equal(1, MinDistance(new(2, 0), new(0, 0), new(1, 0)));
    }
}
