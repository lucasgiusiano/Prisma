namespace Prisma.Core.Brightness;

/// <summary>Un punto en el mapa, en grados (latitud norte y longitud este positivas).</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;
}

/// <summary>
/// Amanecer y atardecer con la ecuación de salida del sol (precisión de un par de minutos, de sobra para
/// cambiar el brillo). Todo local: no consulta ningún servicio.
/// </summary>
public static class SunTimes
{
    private static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private const double Deg = Math.PI / 180;

    /// <summary>
    /// Amanecer y atardecer del día <paramref name="date"/> en la zona horaria <paramref name="zone"/>.
    /// Null si ese día el sol no sale o no se pone (cerca de los polos).
    /// </summary>
    public static (DateTime Sunrise, DateTime Sunset)? For(DateOnly date, GeoPoint where, TimeZoneInfo zone)
    {
        // Días desde J2000 hasta el mediodía del día pedido, corregido por la longitud: el tránsito del
        // sol por el meridiano del lugar (mediodía solar) cae cerca de las 12 locales.
        var n = Math.Round((date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc) - J2000).TotalDays);
        var jStar = n - where.Longitude / 360;
        var m = Normalize(357.5291 + 0.98560028 * jStar);
        var c = 1.9148 * Sin(m) + 0.02 * Sin(2 * m) + 0.0003 * Sin(3 * m);
        var lambda = Normalize(m + c + 180 + 102.9372);
        var transit = jStar + 0.0053 * Sin(m) - 0.0069 * Sin(2 * lambda);
        var sinDecl = Sin(lambda) * Sin(23.4397);
        var cosDecl = Math.Cos(Math.Asin(sinDecl));
        // -0,833°: el sol se ve por encima del horizonte un poco antes por la refracción y su radio.
        var cosHour = (Sin(-0.833) - Sin(where.Latitude) * sinDecl) / (Math.Cos(where.Latitude * Deg) * cosDecl);
        if (cosHour is < -1 or > 1) return null;
        var hourAngle = Math.Acos(cosHour) / Deg / 360;
        DateTime Local(double days) => TimeZoneInfo.ConvertTimeFromUtc(J2000.AddDays(days), zone);
        return (Local(transit - hourAngle), Local(transit + hourAngle));
    }

    private static double Sin(double degrees) => Math.Sin(degrees * Deg);
    private static double Normalize(double degrees) => ((degrees % 360) + 360) % 360;
}
