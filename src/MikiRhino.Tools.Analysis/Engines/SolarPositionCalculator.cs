using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Engines;

public static class SolarPositionCalculator
{
    private const double Rad = Math.PI / 180;
    private static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    // NOAA Solar Calculator (Meeus): https://gml.noaa.gov/grad/solcalc/calcdetails.html
    // Geometric solar centre, no atmospheric refraction. East longitude is positive.
    public static SolarPosition ComputeSunPosition(double latitudeDeg, double longitudeDeg, DateTime utcTime)
    {
        if (utcTime.Kind != DateTimeKind.Utc || !(Math.Abs(latitudeDeg) <= 90 && Math.Abs(longitudeDeg) <= 180))
            throw AnalysisI18n.Error("analysis.utc");
        var t = (utcTime - J2000).TotalDays / 36525;
        var longitude = (280.46646 + t * (36000.76983 + 0.0003032 * t)) % 360;
        var anomaly = Rad * (357.52911 + t * (35999.05029 - 0.0001537 * t));
        var eccentricity = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        var centre = Math.Sin(anomaly) * (1.914602 - t * (0.004817 + 0.000014 * t)) +
            Math.Sin(2 * anomaly) * (0.019993 - 0.000101 * t) + Math.Sin(3 * anomaly) * 0.000289;
        var omega = Rad * (125.04 - 1934.136 * t);
        var apparentLongitude = Rad * (longitude + centre - 0.00569 - 0.00478 * Math.Sin(omega));
        var obliquity = Rad * (23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - 0.001813 * t))) / 60) / 60 + 0.00256 * Math.Cos(omega));
        var declination = Math.Asin(Math.Sin(obliquity) * Math.Sin(apparentLongitude));
        var y = Math.Pow(Math.Tan(obliquity / 2), 2);
        var l = longitude * Rad;
        var equationMinutes = 4 / Rad * (y * Math.Sin(2*l) - 2*eccentricity*Math.Sin(anomaly) +
            4*eccentricity*y*Math.Sin(anomaly)*Math.Cos(2*l) - y*y*Math.Sin(4*l)/2 -
            1.25*eccentricity*eccentricity*Math.Sin(2*anomaly));
        var hourAngle = Rad * ((utcTime.TimeOfDay.TotalMinutes + equationMinutes + 4 * longitudeDeg) / 4 - 180);
        var lat = latitudeDeg * Rad;
        var east = -Math.Cos(declination) * Math.Sin(hourAngle);
        var north = Math.Cos(lat) * Math.Sin(declination) - Math.Sin(lat) * Math.Cos(declination) * Math.Cos(hourAngle);
        var up = Math.Sin(lat) * Math.Sin(declination) + Math.Cos(lat) * Math.Cos(declination) * Math.Cos(hourAngle);
        return new(Math.Asin(Math.Clamp(up, -1, 1)) / Rad, (Math.Atan2(east, north) / Rad + 360) % 360, new(east, north, up), up > 0);
    }
}
