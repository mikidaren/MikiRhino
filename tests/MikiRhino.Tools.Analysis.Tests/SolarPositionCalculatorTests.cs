using MikiRhino.Tools.Analysis.Engines;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class SolarPositionCalculatorTests
{
    // Golden values from independent US Naval Observatory solar RA/declination and local sidereal time,
    // converted to geometric alt/az at zero elevation (UTC ~= UT1). Degrees east and north-clockwise.
    // https://aa.usno.navy.mil/faq/sun_approx  https://aa.usno.navy.mil/faq/GAST  https://aa.usno.navy.mil/faq/alt_az
    [Theory]
    [InlineData(39.904, 116.407, 3, 20, 4, 49.8034, 171.5433)]
    [InlineData(51.507, -0.128, 3, 20, 12, 38.6139, 177.4954)]
    [InlineData(0, 0, 3, 20, 10, 58.1649, 89.7827)]
    [InlineData(39.904, 116.407, 6, 21, 4, 73.1790, 167.0439)]
    [InlineData(51.507, -0.128, 6, 21, 12, 61.9235, 178.8144)]
    [InlineData(0, 0, 6, 21, 10, 52.2561, 49.4808)]
    [InlineData(39.904, 116.407, 12, 21, 4, 26.5933, 176.7914)]
    [InlineData(51.507, -0.128, 12, 21, 12, 15.0569, 180.2818)]
    [InlineData(0, 0, 12, 21, 10, 52.9437, 131.3004)]
    public void MatchesIndependentEphemeris(double lat, double lon, int month, int day, int hour, double altitude, double azimuth)
    {
        var s = SolarPositionCalculator.ComputeSunPosition(lat, lon, new(2024, month, day, hour, 0, 0, DateTimeKind.Utc));
        Assert.InRange(Math.Abs(s.AltitudeDeg - altitude), 0, 1.5);
        Assert.InRange(Math.Abs(Math.IEEERemainder(s.AzimuthDeg - azimuth, 360)), 0, 1.5);
        Assert.Equal(1, s.DirectionEastNorthUp.Length, 10);
        Assert.Equal(Math.Sin(s.AltitudeDeg * Math.PI / 180), s.DirectionEastNorthUp.Z, 10);
        Assert.Equal(s.AzimuthDeg, (Math.Atan2(s.DirectionEastNorthUp.X, s.DirectionEastNorthUp.Y) * 180 / Math.PI + 360) % 360, 10);
    }

    [Fact]
    public void MidnightSunPolarNightAndUtcAreExplicit()
    {
        var summer = new DateTime(2024, 6, 21, 0, 0, 0, DateTimeKind.Utc);
        var midnight = SolarPositionCalculator.ComputeSunPosition(75, 0, summer);
        Assert.True(midnight.IsAboveHorizon);
        Assert.InRange(midnight.AzimuthDeg, 350, 360);
        Assert.InRange(SolarPositionCalculator.ComputeSunPosition(75, 0, summer.AddHours(1)).AzimuthDeg, 0, 20);
        Assert.False(SolarPositionCalculator.ComputeSunPosition(75, 0, summer.AddMonths(6).AddHours(12)).IsAboveHorizon);
        Assert.False(SolarPositionCalculator.ComputeSunPosition(0, 0, summer).IsAboveHorizon);
        Assert.Throws<InvalidOperationException>(() => SolarPositionCalculator.ComputeSunPosition(0, 0, DateTime.SpecifyKind(summer, DateTimeKind.Unspecified)));
    }
}
