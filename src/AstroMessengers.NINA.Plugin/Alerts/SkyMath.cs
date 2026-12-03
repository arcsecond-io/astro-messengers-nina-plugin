using System;

namespace AstroMessengers.NINA.Plugin.Alerts;

/// <summary>
/// Where an event is in this site's sky, without NINA (so it is tested anywhere). J2000 coordinates are
/// used as they are: precession since 2000 is under half a degree, far below what a minimum altitude
/// decides. No refraction.
/// </summary>
public static class SkyMath {
    private const double Deg = Math.PI / 180;

    /// <summary>Greenwich mean sidereal time, in degrees (IAU 1982, enough to a fraction of a second).</summary>
    public static double GreenwichSiderealDegrees(DateTime utc) {
        var jd = utc.ToUniversalTime().ToOADate() + 2415018.5;
        var t = (jd - 2451545.0) / 36525.0;
        var gmst = 280.46061837 + 360.98564736629 * (jd - 2451545.0) + 0.000387933 * t * t - t * t * t / 38710000.0;
        return Normalize(gmst);
    }

    /// <summary>Altitude and azimuth (degrees, azimuth from north through east) of RA/Dec at a site, at a moment.</summary>
    public static (double Altitude, double Azimuth) AltAz(double raDeg, double decDeg, double latitudeDeg, double longitudeDeg, DateTime utc) {
        var hourAngle = Normalize(GreenwichSiderealDegrees(utc) + longitudeDeg - raDeg) * Deg;
        var dec = decDeg * Deg;
        var lat = latitudeDeg * Deg;
        var sinAlt = Math.Sin(dec) * Math.Sin(lat) + Math.Cos(dec) * Math.Cos(lat) * Math.Cos(hourAngle);
        var alt = Math.Asin(Math.Clamp(sinAlt, -1, 1));
        var y = -Math.Cos(dec) * Math.Sin(hourAngle);
        var x = Math.Sin(dec) * Math.Cos(lat) - Math.Cos(dec) * Math.Sin(lat) * Math.Cos(hourAngle);
        var az = Normalize(Math.Atan2(y, x) / Deg);
        return (alt / Deg, az);
    }

    private static double Normalize(double degrees) {
        var d = degrees % 360;
        return d < 0 ? d + 360 : d;
    }
}

/// <summary>The site an event is judged from: the active NINA profile's, and its custom horizon if any.</summary>
public sealed record ObservingSite(double LatitudeDeg, double LongitudeDeg, Func<double, double?>? HorizonAltitudeAt = null);
