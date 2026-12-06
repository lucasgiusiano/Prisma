using System.Globalization;

namespace Prisma.Core.Taskbar;

/// <summary>Color en formato TranslucentTB: #RGB, #RGBA, #RRGGBB o #RRGGBBAA.</summary>
public readonly record struct HexColor(byte R, byte G, byte B, byte A)
{
    public static bool TryParse(string? text, out HexColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (!s.All(Uri.IsHexDigit)) return false;

        if (s.Length is 3 or 4)
            s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length == 6) s += "FF";
        if (s.Length != 8) return false;

        byte P(int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = new HexColor(P(0), P(2), P(4), P(6));
        return true;
    }

    public static HexColor Parse(string? text) => TryParse(text, out var c) ? c : new HexColor(0, 0, 0, 0);

    /// <summary>Formato que espera ACCENT_POLICY.GradientColor (0xAABBGGRR).</summary>
    public uint ToAbgr() => ((uint)A << 24) | ((uint)B << 16) | ((uint)G << 8) | R;

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}
