using MikiRhino.Tools.Site.Localization;

namespace MikiRhino.Tools.Site.Models;

public readonly record struct SitePoint2D(double X, double Y);
public readonly record struct SiteLatLon(double Latitude, double Longitude);

public sealed record SiteOrigin
{
    public SiteOrigin(double latitude, double longitude, double radiusM = 500)
    {
        ValidateCoordinate(latitude, longitude);
        if (!double.IsFinite(radiusM) || radiusM < 10 || radiusM > 2500) throw SiteI18n.Error("site.invalidOrigin");
        Latitude = latitude;
        Longitude = longitude;
        RadiusM = radiusM;
    }

    public double Latitude { get; }
    public double Longitude { get; }
    public double RadiusM { get; }

    public static void ValidateCoordinate(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180)
            throw SiteI18n.Error("site.invalidCoordinate");
    }
}
