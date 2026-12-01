using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class LocalMetricProjectionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(48.137, 11.575)]
    [InlineData(-33.86, 151.20)]
    [InlineData(89.999, 179.999)]
    [InlineData(90, 45)]
    [InlineData(-90, -120)]
    [InlineData(0, 179.999)]
    public void LocalTangentCoordinatesRoundTripWithinFiveCentimetresAndMatchHaversine(double latitude, double longitude)
    {
        var origin = new SiteOrigin(latitude, longitude, 2500);
        var projection = new LocalMetricProjection(origin);
        foreach (var point in new[] { new SitePoint2D(1000, 0), new SitePoint2D(0, 1000), new SitePoint2D(-700, -700), new SitePoint2D(1500, 1800) })
        {
            var geographic = projection.Inverse(point);
            var roundTrip = projection.Forward(geographic.Latitude, geographic.Longitude);
            var error = Math.Sqrt(Math.Pow(roundTrip.X - point.X, 2) + Math.Pow(roundTrip.Y - point.Y, 2));
            Assert.True(error < .05, $"Round-trip error {error:R} m");
            var planarDistance = Math.Sqrt(point.X * point.X + point.Y * point.Y);
            var geographicDistance = Haversine(new(latitude, longitude), geographic);
            Assert.True(Math.Abs(planarDistance / geographicDistance - 1) < .002);
            Assert.InRange(geographic.Longitude, -180, 180);
        }
    }

    [Fact]
    public void PairwiseDistancesAreAccurateAndEastNorthAxesHaveExpectedSigns()
    {
        var projection = new LocalMetricProjection(new(48.137, 11.575, 2500));
        var a = new SitePoint2D(-1800, -1000);
        var b = new SitePoint2D(1800, 1000);
        var distance = Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        Assert.True(Math.Abs(distance / Haversine(projection.Inverse(a), projection.Inverse(b)) - 1) < .002);
        Assert.True(projection.Forward(48.137, 11.576).X > 0);
        Assert.True(projection.Forward(48.138, 11.575).Y > 0);
        Assert.True(Math.Abs(projection.Forward(48.137, 11.575).X) < 1e-8);
        Assert.True(Math.Abs(projection.Forward(48.137, 11.575).Y) < 1e-8);
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(9.99)] [InlineData(2500.01)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void RejectsInvalidRadius(double radius) => Assert.Throws<InvalidOperationException>(() => new SiteOrigin(0, 0, radius));

    [Theory]
    [InlineData(91, 0)] [InlineData(-91, 0)] [InlineData(0, 181)] [InlineData(0, -181)] [InlineData(double.NaN, 0)] [InlineData(0, double.PositiveInfinity)]
    public void RejectsInvalidWgs84Coordinates(double latitude, double longitude)
    {
        Assert.Throws<InvalidOperationException>(() => new SiteOrigin(latitude, longitude));
        Assert.Throws<InvalidOperationException>(() => new LocalMetricProjection(new(0, 0)).Forward(latitude, longitude));
    }

    [Fact]
    public void RejectsAmbiguousFarHemisphereAndNonfiniteLocalCoordinates()
    {
        var projection = new LocalMetricProjection(new(0, 0));
        Assert.Throws<InvalidOperationException>(() => projection.Forward(0, 180));
        Assert.Throws<InvalidOperationException>(() => projection.Inverse(new(double.NaN, 0)));
        Assert.Throws<InvalidOperationException>(() => projection.Inverse(new(LocalMetricProjection.EarthRadiusM, 0)));
    }

    internal static double Haversine(SiteLatLon a, SiteLatLon b)
    {
        const double radians = Math.PI / 180;
        var h = Math.Pow(Math.Sin((b.Latitude - a.Latitude) * radians / 2), 2) + Math.Cos(a.Latitude * radians) * Math.Cos(b.Latitude * radians) * Math.Pow(Math.Sin((b.Longitude - a.Longitude) * radians / 2), 2);
        return 2 * LocalMetricProjection.EarthRadiusM * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
    }
}
