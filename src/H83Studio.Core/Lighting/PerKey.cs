namespace H83Studio.Core.Lighting;

/// <summary>What the firmware's per-key colour support reports (VIA custom channel 0, value 0x01).</summary>
/// <param name="Kind">'F' = factory firmware with the H83 add-on; other values = KBStudio's own firmware.</param>
/// <param name="MacroBytes">Macro space left for macros (the colours live at the end of the macro area), or null if unlimited.</param>
/// <param name="Features">Add-on feature bits (INFO byte 6, add-on 3.2 and later; 0 before): see <see cref="PerKeyFeatures"/>.</param>
public sealed record PerKeyInfo(int Version, int LedCount, bool Enabled, char Kind, int? MacroBytes, int Features = 0)
{
    /// <summary>True when the add-on can colour the Fn highlight by kind of function (<see cref="LayerSchemeMode.ByType"/>).</summary>
    public bool SupportsLayerByType => (Features & PerKeyFeatures.LayerByType) != 0;
}

/// <summary>Feature bits reported in INFO byte 6 (add-on 3.1 leaves the byte as sent, so it reads 0).</summary>
public static class PerKeyFeatures
{
    public const int LayerByType = 0x01;
}

/// <summary>What a key does when pressed while per-key colours are on.</summary>
public enum ReactionMode : byte { None = 0, Flash = 1, Rainbow = 2, Wave = 3 }

/// <summary>Key-press reaction: mode, reaction colour (hue/saturation) and speed (0 slow .. 255 fast).</summary>
public readonly record struct Reaction(ReactionMode Mode, byte H, byte S, byte Speed)
{
    /// <summary>Reaction length in milliseconds, as computed by the firmware add-on.</summary>
    public int DurationMs => 150 + (255 - Speed) * 6;

    public const int ByteSize = 4;

    public byte[] ToBytes() => [(byte)Mode, H, S, Speed];

    public static Reaction? FromBytes(ReadOnlySpan<byte> b) =>
        b.Length < ByteSize || b[0] > (byte)ReactionMode.Wave ? null : new((ReactionMode)b[0], b[1], b[2], b[3]);
}

/// <summary>
/// Value ids of the H83 add-on on VIA custom channel 0 (same numbers as firmware-src/factory-patch/h83_patch.c).
/// </summary>
public static class PerKeyValue
{
    public const byte Channel = 0;
    public const byte Info = 0x01;       // get: version, LED count, enabled, kind, macro bytes
    public const byte Colors = 0x02;     // get/set: up to 9 LEDs per packet
    public const byte Fill = 0x03;       // set: every LED one colour
    public const byte Enable = 0x04;     // set: per-key on/off
    public const byte Reaction = 0x05;   // get/set: key-press reaction
    public const byte Indicators = 0x06; // get/set: Caps Lock and battery styles (v2+)
    public const byte Layers = 0x07;     // get/set: layer colour scheme (v3+)
    public const byte State = 0x08;      // get: layer_state, default_layer_state (v3+)
    public const byte Bootloader = 0x7F; // set: "BOOT"
}

/// <summary>How a factory indicator (Caps Lock, battery on the space bar) is shown when the add-on version is 2 or later.</summary>
public enum IndicatorMode : byte { Factory = 0, Custom = 1, Hidden = 2 }

/// <summary>Style of one indicator: mode plus the colour used when <see cref="IndicatorMode.Custom"/>.</summary>
public readonly record struct IndicatorStyle(IndicatorMode Mode, Hsv Color)
{
    public static IndicatorStyle Default => new(IndicatorMode.Factory, new Hsv(0, 255, 255));
}

/// <summary>The two indicators the add-on can restyle.</summary>
public readonly record struct Indicators(IndicatorStyle CapsLock, IndicatorStyle Battery)
{
    public const int ByteSize = 8;

    public byte[] ToBytes() =>
        [(byte)CapsLock.Mode, CapsLock.Color.H, CapsLock.Color.S, CapsLock.Color.V,
         (byte)Battery.Mode, Battery.Color.H, Battery.Color.S, Battery.Color.V];

    public static Indicators? FromBytes(ReadOnlySpan<byte> b) =>
        b.Length < 8 || b[0] > 2 || b[4] > 2 ? null
            : new(new((IndicatorMode)b[0], new Hsv(b[1], b[2], b[3])), new((IndicatorMode)b[4], new Hsv(b[5], b[6], b[7])));
}

/// <summary>How the keys with a function on the held layer are coloured.</summary>
public enum LayerSchemeMode : byte
{
    Off = 0,
    /// <summary>One colour per layer.</summary>
    PerLayer = 1,
    /// <summary>A fixed colour by kind of function (add-on 3.2, <see cref="PerKeyInfo.SupportsLayerByType"/>).</summary>
    ByType = 2,
}

/// <summary>
/// Colour scheme shown while a layer above the base layer is held (Fn): keys that do something on that layer take
/// the layer colour (or a colour by kind of function), the rest are dimmed to <see cref="Dim"/>/255 of their colour
/// (0 = off). Add-on version 3 or later. (Add-on 3.2 and 3.3 also left the effect, hue, saturation and speed keys
/// unhighlighted while per-key colours were on; 3.4 highlights them like any other lighting key.)
/// </summary>
public sealed record LayerScheme(LayerSchemeMode Mode, byte Dim, Hsv[] Colors)
{
    public bool Enabled => Mode != LayerSchemeMode.Off;

    public const int Layers = 4;
    public const int ByteSize = 2 + Layers * 3;

    public byte[] ToBytes()
    {
        var b = new byte[2 + Layers * 3];
        b[0] = (byte)Mode; b[1] = Dim;
        for (int l = 0; l < Layers; l++)
        {
            var c = l < Colors.Length ? Colors[l] : new Hsv(128, 255, 255);
            b[2 + l * 3] = c.H; b[3 + l * 3] = c.S; b[4 + l * 3] = c.V;
        }
        return b;
    }

    public static LayerScheme? FromBytes(ReadOnlySpan<byte> b)
    {
        if (b.Length < 2 + Layers * 3 || b[0] > (byte)LayerSchemeMode.ByType) return null;
        var colors = new Hsv[Layers];
        for (int l = 0; l < Layers; l++) colors[l] = new Hsv(b[2 + l * 3], b[3 + l * 3], b[4 + l * 3]);
        return new LayerScheme((LayerSchemeMode)b[0], b[1], colors);
    }

    public LayerScheme WithColor(int layer, Hsv color)
    {
        var c = (Hsv[])Colors.Clone();
        c[layer] = color;
        return this with { Colors = c };
    }
}

/// <summary>Live layer state: held layers and the base layer chosen by the Win/Mac switch (bit masks).</summary>
public readonly record struct LayerStateInfo(byte Active, byte Default)
{
    /// <summary>Base layer (lowest bit of the default layer mask).</summary>
    public int BaseLayer => Default == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(Default);
    /// <summary>Highest layer in effect.</summary>
    public int TopLayer => (Active | Default) == 0 ? 0 : 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)(Active | Default));
    /// <summary>True when the Win/Mac switch is on Mac (base layer 2 on the H83 Pro).</summary>
    public bool IsMac => BaseLayer >= 2;
}

/// <summary>A colour as stored by the firmware: hue, saturation and value, 0-255 each.</summary>
public readonly record struct Hsv(byte H, byte S, byte V);

/// <summary>
/// LED numbering of the H83 Pro (Inland V83P RGB Matrix): 82 key LEDs plus 10 side LEDs.
/// Taken from the factory firmware's g_led_config (0x0800BB10), identical to QMK's keyboard.json.
/// </summary>
public static class LedMap
{
    public const int LedCount = 92;
    public const int NoLed = 255;

    private static readonly byte[,] MatrixToLed =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 255, 255 },
        { 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 255, 28 },
        { 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 255, 43 },
        { 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 255, 56, 255, 57 },
        { 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 255, 255, 69, 70, 71 },
        { 72, 73, 74, 255, 255, 75, 255, 255, 255, 76, 77, 78, 255, 79, 80, 81 },
    };

    /// <summary>Side LEDs, top to bottom.</summary>
    public static readonly int[] LeftSide = [82, 83, 84, 85, 86];
    public static readonly int[] RightSide = [87, 88, 89, 90, 91];

    /// <summary>LED index of a key, or null (e.g. the knob has no LED).</summary>
    public static int? Led(int row, int col)
    {
        if (row < 0 || row >= 6 || col < 0 || col >= 16) return null;
        var led = MatrixToLed[row, col];
        return led == NoLed ? null : led;
    }

    /// <summary>Splits a set of LEDs into runs of consecutive indices, each at most <paramref name="maxRun"/> long.</summary>
    public static IEnumerable<(int Start, int Count)> Runs(IEnumerable<int> leds, int maxRun)
    {
        var sorted = leds.Where(l => l is >= 0 and < LedCount).Distinct().Order().ToList();
        int i = 0;
        while (i < sorted.Count)
        {
            int start = sorted[i], count = 1;
            while (i + count < sorted.Count && sorted[i + count] == start + count && count < maxRun) count++;
            yield return (start, count);
            i += count;
        }
    }

    /// <summary>HSV (0-255) to RGB, same formula as the firmware add-on.</summary>
    public static (byte R, byte G, byte B) ToRgb(Hsv c)
    {
        if (c.S == 0) return (c.V, c.V, c.V);
        int region = c.H / 43;
        int rem = (c.H - region * 43) * 6;
        byte p = (byte)((c.V * (255 - c.S)) >> 8);
        byte q = (byte)((c.V * (255 - ((c.S * rem) >> 8))) >> 8);
        byte t = (byte)((c.V * (255 - ((c.S * (255 - rem)) >> 8))) >> 8);
        return region switch
        {
            0 => (c.V, t, p),
            1 => (q, c.V, p),
            2 => (p, c.V, t),
            3 => (p, q, c.V),
            4 => (t, p, c.V),
            _ => (c.V, p, q),
        };
    }
}
