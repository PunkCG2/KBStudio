using System.Text.Json;

namespace H83Studio.Core.Layout;

/// <summary>A physical key. Units are key widths (1u). EncoderIndex is set for a knob.</summary>
public sealed record KeyPosition(int Row, int Col, double X, double Y, double Width, double Height, int? EncoderIndex);

/// <summary>
/// VIA v3 keyboard definition (subset): ids, matrix size, menus and the KLE keymap.
/// Supports KLE properties x, y, w, h and the VIA encoder legend "\n\n\n\n\n\n\n\n\neN".
/// </summary>
public sealed class KeyboardDefinition
{
    public required string Name { get; init; }
    public required ushort VendorId { get; init; }
    public required ushort ProductId { get; init; }
    public required int Rows { get; init; }
    public required int Cols { get; init; }
    public required IReadOnlyList<string> Menus { get; init; }
    public required IReadOnlyList<KeyPosition> Keys { get; init; }

    /// <summary>
    /// True when the firmware's encoder slot 0 is the physical clockwise turn (VIA assumes slot 1).
    /// Verified on the H83 Pro: slot 0 holds KC_VOLU and turning clockwise raises the volume.
    /// </summary>
    public bool EncoderReversed { get; init; }

    public double Width => Keys.Max(k => k.X + k.Width);
    public double Height => Keys.Max(k => k.Y + k.Height);
    public int EncoderCount => Keys.Where(k => k.EncoderIndex is not null).Select(k => k.EncoderIndex!.Value).DefaultIfEmpty(-1).Max() + 1;
    public bool HasRgbMatrix => Menus.Contains("qmk_rgb_matrix");

    public static KeyboardDefinition H83Pro { get; } = LoadEmbedded("H83Studio.Core.h83pro.json", encoderReversed: true);

    public static KeyboardDefinition LoadEmbedded(string resource, bool encoderReversed = false)
    {
        using var s = typeof(KeyboardDefinition).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Resource {resource} missing.");
        var def = Parse(s);
        return encoderReversed ? def.WithEncoderReversed() : def;
    }

    private KeyboardDefinition WithEncoderReversed() => new()
    {
        Name = Name, VendorId = VendorId, ProductId = ProductId, Rows = Rows, Cols = Cols,
        Menus = Menus, Keys = Keys, EncoderReversed = true,
    };

    public static KeyboardDefinition Parse(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var matrix = root.GetProperty("matrix");
        var menus = root.TryGetProperty("menus", out var m)
            ? m.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList()
            : [];

        return new KeyboardDefinition
        {
            Name = root.GetProperty("name").GetString()!,
            VendorId = ParseHex(root.GetProperty("vendorId").GetString()!),
            ProductId = ParseHex(root.GetProperty("productId").GetString()!),
            Rows = matrix.GetProperty("rows").GetInt32(),
            Cols = matrix.GetProperty("cols").GetInt32(),
            Menus = menus,
            Keys = ParseKle(root.GetProperty("layouts").GetProperty("keymap")),
        };
    }

    private static ushort ParseHex(string s) => Convert.ToUInt16(s, 16);

    private static List<KeyPosition> ParseKle(JsonElement keymap)
    {
        var keys = new List<KeyPosition>();
        double y = 0;
        foreach (var row in keymap.EnumerateArray())
        {
            double x = 0, w = 1, h = 1;
            foreach (var item in row.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    if (item.TryGetProperty("x", out var px)) x += px.GetDouble();
                    if (item.TryGetProperty("y", out var py)) y += py.GetDouble();
                    if (item.TryGetProperty("w", out var pw)) w = pw.GetDouble();
                    if (item.TryGetProperty("h", out var ph)) h = ph.GetDouble();
                    continue;
                }
                var labels = item.GetString()!.Split('\n');
                var rc = labels[0].Split(',');
                int? encoder = labels.Length > 9 && labels[9].StartsWith('e') && int.TryParse(labels[9][1..], out var e) ? e : null;
                keys.Add(new KeyPosition(int.Parse(rc[0]), int.Parse(rc[1]), x, y, w, h, encoder));
                x += w;
                w = 1;
                h = 1;
            }
            y += 1;
        }
        return keys;
    }
}
