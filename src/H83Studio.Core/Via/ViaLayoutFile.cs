using System.Text.Json;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Macros;

namespace H83Studio.Core.Via;

/// <summary>
/// VIA's "Save + Load" layout file, converted to and from <see cref="KeyboardBackup"/>:
/// <code>
/// { "name": "...", "vendorProductId": VID&lt;&lt;16 | PID,
///   "macros": ["text", ...], "layers": [["KC_ESC", ...], ...],   // per layer, keycodes in matrix order (row * cols + col)
///   "encoders": [[["KC_VOLD", "KC_VOLU"]], ...] }                 // per layer, per encoder, [ccw, cw]
/// </code>
/// Unknown fields are ignored. Only layers, encoders and macros travel: VIA's file has no per-key colours, and the
/// lighting it may carry is not read.
/// <para>
/// Macros: VIA (protocol 11+) writes the same text syntax as <see cref="MacroCodec"/>: literal text, {KC_X} tap,
/// {KC_A,KC_B} chord, {+KC_X} / {-KC_X} press / release, {NNN} delay in ms. Gaps, not verified against VIA itself:
/// how VIA escapes literal braces (MacroCodec uses \{ and \}); characters outside printable ASCII, which MacroCodec
/// refuses; and keycode names newer than the app's catalog. A macro or key the app cannot parse refuses the whole
/// file instead of being dropped.
/// </para>
/// </summary>
public static class ViaLayoutFile
{
    public static uint VendorProductId(KeyboardDefinition def) => (uint)def.VendorId << 16 | def.ProductId;

    /// <summary>True when the text is a JSON object with VIA's <c>vendorProductId</c> field.</summary>
    public static bool LooksLikeVia(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("vendorProductId", out _);
        }
        catch (JsonException) { return false; }
    }

    public static string Write(KeyboardBackup backup, KeyboardDefinition def)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("name", def.Name);
            w.WriteNumber("vendorProductId", VendorProductId(def));
            w.WriteStartArray("macros");
            foreach (var m in backup.Macros) w.WriteStringValue(m);
            w.WriteEndArray();
            w.WriteStartArray("layers");
            foreach (var layer in backup.Layers)
            {
                w.WriteStartArray();
                foreach (var k in layer) w.WriteStringValue(k);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteStartArray("encoders");
            foreach (var layer in backup.Encoders)
            {
                w.WriteStartArray();
                for (int e = 0; e + 1 < layer.Count; e += 2)
                {
                    w.WriteStartArray();
                    w.WriteStringValue(layer[e]);     // ccw
                    w.WriteStringValue(layer[e + 1]); // cw
                    w.WriteEndArray();
                }
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Reads a VIA layout file for <paramref name="def"/>. Throws <see cref="FormatException"/> with a message for the
    /// user when the file is for another keyboard or malformed. Keycodes are normalised to the app's names.
    /// </summary>
    public static KeyboardBackup Read(string json, KeyboardDefinition def, KeycodeCatalog catalog)
    {
        if (json.Length > KbsFile.MaxBytes) throw Invalid(L.T("archivo demasiado grande", "file too large"));
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw Invalid(L.T("no es JSON", "not JSON")); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid(L.T("no es un objeto JSON", "not a JSON object"));
            if (!root.TryGetProperty("vendorProductId", out var vp) || vp.ValueKind != JsonValueKind.Number || !vp.TryGetInt64(out long id))
                throw Invalid(L.T("falta vendorProductId", "vendorProductId is missing"));
            if (id != VendorProductId(def))
                throw new FormatException(L.T($"El archivo de VIA es para otro teclado (VID:PID {id >> 16 & 0xFFFF:X4}:{id & 0xFFFF:X4}); este es {def.VendorId:X4}:{def.ProductId:X4} ({def.Name}).",
                    $"The VIA file is for another keyboard (VID:PID {id >> 16 & 0xFFFF:X4}:{id & 0xFFFF:X4}); this one is {def.VendorId:X4}:{def.ProductId:X4} ({def.Name})."));

            string Key(JsonElement e, string where)
            {
                ushort v;
                if (e.ValueKind == JsonValueKind.String && catalog.TryParse(e.GetString()!, out v)) return catalog.ToCode(v);
                if (e.ValueKind == JsonValueKind.Number && e.TryGetUInt16(out v)) return catalog.ToCode(v);
                throw Invalid(L.T($"keycode desconocido {e.GetRawText()} en {where}", $"unknown keycode {e.GetRawText()} in {where}"));
            }

            var b = new KeyboardBackup { Keyboard = def.Name };
            int keys = def.Rows * def.Cols;
            if (!root.TryGetProperty("layers", out var layers) || layers.ValueKind != JsonValueKind.Array || layers.GetArrayLength() is 0 or > 32)
                throw Invalid(L.T("faltan las capas", "the layers are missing"));
            int l = 0;
            foreach (var layer in layers.EnumerateArray())
            {
                if (layer.ValueKind != JsonValueKind.Array || layer.GetArrayLength() != keys)
                    throw Invalid(L.T($"la capa {l} no tiene {keys} teclas ({def.Rows}×{def.Cols})", $"layer {l} does not have {keys} keys ({def.Rows}×{def.Cols})"));
                var list = new List<string>(keys);
                foreach (var k in layer.EnumerateArray())
                {
                    int r = list.Count / def.Cols, c = list.Count % def.Cols;
                    list.Add(Key(k, L.T($"capa {l}, tecla {r},{c}", $"layer {l}, key {r},{c}")));
                }
                b.Layers.Add(list);
                l++;
            }

            if (root.TryGetProperty("encoders", out var encoders) && encoders.ValueKind != JsonValueKind.Null)
            {
                if (encoders.ValueKind != JsonValueKind.Array || encoders.GetArrayLength() > 32) throw Invalid(L.T("perilla con datos no válidos", "knob with invalid data"));
                int el = 0;
                foreach (var layer in encoders.EnumerateArray())
                {
                    if (layer.ValueKind != JsonValueKind.Array || layer.GetArrayLength() > 32) throw Invalid(L.T("perilla con datos no válidos", "knob with invalid data"));
                    var list = new List<string>();
                    foreach (var pair in layer.EnumerateArray())
                    {
                        if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2) throw Invalid(L.T("perilla con datos no válidos", "knob with invalid data"));
                        foreach (var k in pair.EnumerateArray()) list.Add(Key(k, L.T($"perilla, capa {el}", $"knob, layer {el}")));
                    }
                    b.Encoders.Add(list);
                    el++;
                }
            }

            if (root.TryGetProperty("macros", out var macros) && macros.ValueKind != JsonValueKind.Null)
            {
                if (macros.ValueKind != JsonValueKind.Array || macros.EnumerateArray().Any(m => m.ValueKind != JsonValueKind.String))
                    throw Invalid(L.T("macros no válidas", "invalid macros"));
                var codec = new MacroCodec(catalog);
                int m = 0;
                foreach (var e in macros.EnumerateArray())
                {
                    var text = e.GetString()!;
                    try { codec.Encode([text]); }
                    catch (FormatException ex) { throw Invalid($"Macro M{m}: {ex.Message}"); }
                    b.Macros.Add(text);
                    m++;
                }
            }

            if (b.Problem() is { } problem) throw Invalid(problem);
            return b;
        }
    }

    private static FormatException Invalid(string reason) =>
        new(L.T($"El archivo de VIA no es válido: {reason}.", $"The VIA file is not valid: {reason}."));
}
