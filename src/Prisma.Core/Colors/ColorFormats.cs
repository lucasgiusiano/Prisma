using System.Globalization;

namespace Prisma.Core.Colors;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParseHex(string? s, out Rgb rgb)
    {
        rgb = default;
        if (s is null) return false;
        s = s.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length < 6 || !uint.TryParse(s[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        rgb = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}

public sealed record ColorFormat(string Name, Func<Rgb, string> Format);

public static class ColorFormats
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly IReadOnlyList<ColorFormat> All =
    [
        new("HEX", c => c.Hex),
        new("RGB", c => $"rgb({c.R}, {c.G}, {c.B})"),
        new("HSL", c => { var (h, s, l) = ToHsl(c); return $"hsl({h:0}, {s:0}%, {l:0}%)"; }),
        new("HSV", c => { var (h, s, v) = ToHsv(c); return $"hsv({h:0}, {s:0}%, {v:0}%)"; }),
        new("CMYK", c => { var (cy, m, y, k) = ToCmyk(c); return $"cmyk({cy:0}%, {m:0}%, {y:0}%, {k:0}%)"; }),
        new("Float", c => string.Format(Inv, "({0:0.###}f, {1:0.###}f, {2:0.###}f)", c.R / 255d, c.G / 255d, c.B / 255d)),
        new("Decimal", c => ((c.R << 16) | (c.G << 8) | c.B).ToString(Inv)),
        new("WPF/XAML", c => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}"),
    ];

    public static ColorFormat Get(string name) =>
        All.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = Hue(r, g, b, max, min), l = (max + min) / 2, d = max - min;
        double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        return (h, s * 100, l * 100);
    }

    public static (double H, double S, double V) ToHsv(Rgb c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return (Hue(r, g, b, max, min), max == 0 ? 0 : (max - min) / max * 100, max * 100);
    }

    public static (double C, double M, double Y, double K) ToCmyk(Rgb c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double k = 1 - Math.Max(r, Math.Max(g, b));
        if (k >= 1) return (0, 0, 0, 100);
        return ((1 - r - k) / (1 - k) * 100, (1 - g - k) / (1 - k) * 100, (1 - b - k) / (1 - k) * 100, k * 100);
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        var d = max - min;
        if (d == 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }
}
