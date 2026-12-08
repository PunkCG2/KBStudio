using System.Globalization;

namespace H83Studio.Core.Lighting;

/// <summary>RGB ↔ keyboard HSV helpers.</summary>
public static class ColorMath
{
    /// <summary>
    /// HSV 0-255 whose firmware rendering (<see cref="LedMap.ToRgb"/>) is closest to the given RGB.
    /// Searches every hue around the analytic saturation and value, so typed colours come back as close as possible.
    /// </summary>
    public static Hsv ToHsv(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max == min) return new Hsv(0, 0, (byte)max);
        int s0 = (max - min) * 255 / max;
        Hsv best = new(0, (byte)s0, (byte)max);
        int bestErr = int.MaxValue;
        for (int v = Math.Max(0, max - 2); v <= Math.Min(255, max + 2); v++)
            for (int s = Math.Max(0, s0 - 4); s <= Math.Min(255, s0 + 4); s++)
                for (int h = 0; h < 256; h++)
                {
                    var c = new Hsv((byte)h, (byte)s, (byte)v);
                    var (cr, cg, cb) = LedMap.ToRgb(c);
                    int err = (cr - r) * (cr - r) + (cg - g) * (cg - g) + (cb - b) * (cb - b);
                    if (err < bestErr) { bestErr = err; best = c; if (err == 0) return best; }
                }
        return best;
    }

    public static bool TryParseHex(string text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(ch => new string(ch, 2)));
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        r = (byte)(v >> 16); g = (byte)(v >> 8); b = (byte)v;
        return true;
    }
}
