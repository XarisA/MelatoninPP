namespace MelatoninPP.Core.Scheduling;

/// <summary>
/// NOAA solar-position equations (public-domain astronomy): computes the
/// sun's elevation above the horizon for a UTC instant and a geographic
/// location. Clean-room implementation from the published NOAA Solar
/// Calculator algorithm.
/// </summary>
public static class SolarPosition
{
    /// <summary>
    /// Sun elevation in degrees (positive = above horizon, negative = below).
    /// </summary>
    /// <param name="utc">Instant in UTC.</param>
    /// <param name="latitude">Degrees, north positive (-90..90).</param>
    /// <param name="longitude">Degrees, east positive (-180..180).</param>
    public static double GetElevationDegrees(DateTimeOffset utc, double latitude, double longitude)
    {
        double jd = JulianDay(utc);
        double t = (jd - 2451545.0) / 36525.0; // Julian centuries since J2000

        double l0 = Mod(280.46646 + t * (36000.76983 + 0.0003032 * t), 360.0);
        double m = 357.52911 + t * (35999.05029 - 0.0001537 * t);
        double e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);

        double mRad = Rad(m);
        double c = Math.Sin(mRad) * (1.914602 - t * (0.004817 + 0.000014 * t))
                 + Math.Sin(2.0 * mRad) * (0.019993 - 0.000101 * t)
                 + Math.Sin(3.0 * mRad) * 0.000289;

        double trueLong = l0 + c;
        double omega = 125.04 - 1934.136 * t;
        double apparentLong = trueLong - 0.00569 - 0.00478 * Math.Sin(Rad(omega));

        double eps0 = 23.0 + (26.0 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60.0) / 60.0;
        double eps = eps0 + 0.00256 * Math.Cos(Rad(omega));

        double decl = Math.Asin(Math.Sin(Rad(eps)) * Math.Sin(Rad(apparentLong)));

        // Equation of time, minutes.
        double y = Math.Tan(Rad(eps) / 2.0);
        double y2 = y * y;
        double eot = 4.0 * Deg(
            y * Math.Sin(2.0 * Rad(l0))
            - 2.0 * e * Math.Sin(mRad)
            + 4.0 * e * y * Math.Sin(mRad) * Math.Cos(2.0 * Rad(l0))
            - 0.5 * y2 * Math.Sin(4.0 * Rad(l0))
            - 1.25 * e * e * Math.Sin(2.0 * mRad));

        double utcMinutes = utc.UtcDateTime.TimeOfDay.TotalMinutes;
        double trueSolarTime = utcMinutes + eot + 4.0 * longitude;

        double hourAngle = trueSolarTime / 4.0 - 180.0;

        double latRad = Rad(latitude);
        double cosZenith = Math.Sin(latRad) * Math.Sin(decl)
                         + Math.Cos(latRad) * Math.Cos(decl) * Math.Cos(Rad(hourAngle));
        cosZenith = Math.Clamp(cosZenith, -1.0, 1.0);

        double zenith = Math.Acos(cosZenith);
        return 90.0 - Deg(zenith);
    }

    private static double JulianDay(DateTimeOffset utc)
    {
        // JD 2451545.0 is 2000-01-01T12:00Z.
        var epoch = new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero);
        return 2451545.0 + (utc - epoch).TotalDays;
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180.0;
    private static double Deg(double radians) => radians * 180.0 / Math.PI;
    private static double Mod(double x, double y) => ((x % y) + y) % y;
}
