using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace H83Studio.Core.Keycodes;

public sealed record KeycodeEntry(string Code, string Label, string? Title, ushort Value);

public sealed record KeycodeCategory(string Id, string Label, IReadOnlyList<KeycodeEntry> Keycodes);

/// <summary>
/// QMK keycodes v12 (VIA protocol 12) as published by the VIA app: names, picker categories,
/// and conversion between 16-bit values and text such as "LCTL(KC_A)" or "LT(1,KC_SPC)".
/// </summary>
public sealed partial class KeycodeCatalog
{
    private static readonly string[] PickerCategoryIds = ["basic", "media", "macro", "layers", "special", "qmk_lighting", "custom"];

    // The tables below are methods, not fields: each catalog builds them in its own language (see For).
    private static Dictionary<string, string> CategoryLabels() => new()
    {
        ["basic"] = L.T("Básicas", "Basic"),
        ["media"] = L.T("Multimedia", "Media"),
        ["macro"] = "Macros",
        ["layers"] = L.T("Capas", "Layers"),
        ["special"] = L.T("Especiales", "Special"),
        ["qmk_lighting"] = L.T("Iluminación", "Lighting"),
        ["custom"] = L.T("Del teclado", "Keyboard"),
    };

    // Vendor keycodes of the H83 Pro factory firmware (CUSTOM(n)), named after the user manual.
    private static Dictionary<int, (string Label, string Title)> FactoryCustom() => new()
    {
        [0] = ("BT1", L.T("Bluetooth canal 1. Toque = cambiar a este canal; mantener = emparejar (la tecla parpadea rápido).", "Bluetooth channel 1. Tap = switch to this channel; hold = pair (the key blinks fast).")),
        [1] = ("BT2", L.T("Bluetooth canal 2. Toque = cambiar a este canal; mantener = emparejar (la tecla parpadea rápido).", "Bluetooth channel 2. Tap = switch to this channel; hold = pair (the key blinks fast).")),
        [2] = ("BT3", L.T("Bluetooth canal 3. Toque = cambiar a este canal; mantener = emparejar (la tecla parpadea rápido).", "Bluetooth channel 3. Tap = switch to this channel; hold = pair (the key blinks fast).")),
        [3] = ("2.4G", L.T("Receptor 2.4G. Toque = cambiar a 2.4G; mantener = emparejar.", "2.4G receiver. Tap = switch to 2.4G; hold = pair.")),
        [5] = (L.T("Batería", "Battery"), L.T("En modo inalámbrico, las teclas 1 a 0 se encienden en verde: cada tecla = 10 % de batería.", "In wireless mode, keys 1 to 0 light up green: each key = 10% battery.")),
        [6] = (L.T("Fábrica 6", "Factory 6"), L.T("Función del firmware de fábrica que el manual no documenta (de fábrica está en Fn+End).", "Factory firmware function that the manual does not document (by default it is on Fn+End).")),
    };

    // Clearer cap labels for keycodes the H83 Pro's layer 1 uses by default.
    private static Dictionary<string, string> ManualLabels() => new()
    {
        ["QK_CLEAR_EEPROM"] = L.T("Fábrica\n(3 s)", "Factory\n(3 s)"),
        ["RESET"] = L.T("Modo\nDFU", "DFU\nmode"),
        ["MAGIC_TOGGLE_GUI"] = L.T("Bloq.\nWin", "Lock\nWin"),
    };

    // Explanations taken from the user manual for standard keycodes the H83 Pro uses in a particular way.
    private static Dictionary<string, string> ManualTitles() => new()
    {
        ["QK_CLEAR_EEPROM"] = L.T("Mantener 3 s: restaura los ajustes de fábrica (las luces parpadean 3 veces en rojo). " +
                              "Borra el mapa de teclas, las macros y la iluminación, incluidos los colores por tecla.",
                              "Hold 3 s: restores the factory settings (the lights blink red 3 times). " +
                              "Erases the keymap, the macros and the lighting, including per-key colors."),
        ["RESET"] = L.T("Reinicia el teclado en modo de carga de firmware (DFU). Lo usa la pestaña Firmware.", "Restarts the keyboard in firmware bootloader mode (DFU). Used by the Firmware tab."),
        ["MAGIC_TOGGLE_GUI"] = L.T("Bloquea o desbloquea la tecla Windows.", "Locks or unlocks the Windows key."),
    };

    // Modifier bits used by QK_MODS / mod-tap (5-bit: CTL, SFT, ALT, GUI, RIGHT).
    private static readonly (string Name, int Bits)[] ModNames =
    [
        ("LCTL", 0x01), ("LSFT", 0x02), ("LALT", 0x04), ("LGUI", 0x08),
        ("RCTL", 0x11), ("RSFT", 0x12), ("RALT", 0x14), ("RGUI", 0x18),
    ];

    private readonly Dictionary<string, ushort> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ushort, string> _nameByValue = new();
    private readonly Dictionary<ushort, string> _labelByValue = new();
    private readonly Dictionary<ushort, string> _titleByValue = new();
    private readonly Dictionary<string, int> _consts = new();
    private readonly Dictionary<string, string> _manualTitles = ManualTitles();

    public IReadOnlyList<KeycodeCategory> Categories { get; }

    public static KeycodeCatalog Default { get; } = LoadEmbedded();

    private KeycodeCatalog(JsonDocument doc)
    {
        var root = doc.RootElement;
        var categoryLabels = CategoryLabels();
        var factoryCustom = FactoryCustom();
        foreach (var p in root.GetProperty("consts").EnumerateObject()) _consts[p.Name] = p.Value.GetInt32();
        foreach (var p in root.GetProperty("named").EnumerateObject())
        {
            var v = (ushort)p.Value.GetInt32();
            _byName[p.Name] = v;
            _nameByValue.TryAdd(v, p.Name); // first (canonical) name wins
        }

        // Modern QMK names that the VIA v12 table spells differently.
        if (_byName.TryGetValue("RESET", out var boot)) _byName.TryAdd("QK_BOOT", boot);

        var categories = new List<KeycodeCategory>();
        foreach (var menu in root.GetProperty("menus").EnumerateArray())
        {
            var id = menu.GetProperty("id").GetString()!;
            var entries = new List<KeycodeEntry>();
            foreach (var k in menu.GetProperty("keycodes").EnumerateArray())
            {
                var code = k.GetProperty("code").GetString()!;
                var label = k.GetProperty("name").GetString() ?? code;
                var title = k.GetProperty("title").ValueKind == JsonValueKind.String ? k.GetProperty("title").GetString() : null;
                if (k.GetProperty("value").ValueKind != JsonValueKind.Number) continue;
                var value = (ushort)k.GetProperty("value").GetInt32();
                if (value == 0 && code != "KC_NO") continue; // entries not available in v12
                if (id == "layers") (label, title) = DescribeLayerKey(code, label, title);
                if (id == "custom")
                {
                    if (!factoryCustom.TryGetValue(value - root.GetProperty("consts").GetProperty("_QK_KB").GetInt32(), out var f)) continue;
                    (label, title) = f;
                }
                if (_manualTitles.TryGetValue(code, out var manual)) title = manual;
                if (title is not null) _titleByValue.TryAdd(value, title);
                entries.Add(new KeycodeEntry(code, label, title, value));
                _labelByValue.TryAdd(value, label);
                _byName.TryAdd(code, value);
            }
            if (Array.IndexOf(PickerCategoryIds, id) >= 0)
                categories.Add(new KeycodeCategory(id, categoryLabels.GetValueOrDefault(id, id), entries));
        }
        foreach (var (code, label) in ManualLabels())
            if (_byName.TryGetValue(code, out var v)) _labelByValue[v] = label;
        Categories = categories.OrderBy(c => Array.IndexOf(PickerCategoryIds, c.Id)).ToList();
    }

    /// <summary>Spanish label and explanation for layer keys (VIA's names like "Fn1(Fn3)" are cryptic).</summary>
    private static (string Label, string? Title) DescribeLayerKey(string code, string label, string? title)
    {
        switch (code)
        {
            case "FN_MO13": return ("Tri Fn1", L.T("Tri-capa: mantener = capa 1; si mantienes también Tri Fn2 = capa 3. (Distinto de MO(1).)", "Tri-layer: hold = layer 1; if you also hold Tri Fn2 = layer 3. (Different from MO(1).)"));
            case "FN_MO23": return ("Tri Fn2", L.T("Tri-capa: mantener = capa 2; si mantienes también Tri Fn1 = capa 3.", "Tri-layer: hold = layer 2; if you also hold Tri Fn1 = layer 3."));
        }
        var m = LayerKeyRegex().Match(code);
        if (!m.Success) return (label, title);
        string n = m.Groups[2].Value;
        return m.Groups[1].Value switch
        {
            "MO" => (code, L.T($"Mientras la mantienes, activa la capa {n}.", $"While you hold it, activates layer {n}.")),
            "TG" => (code, L.T($"Púlsala para activar la capa {n}; otra vez para desactivarla.", $"Press it to turn layer {n} on; press again to turn it off.")),
            "TO" => (code, L.T($"Cambia a la capa {n} y apaga las demás.", $"Switches to layer {n} and turns the others off.")),
            "TT" => (code, L.T($"Mantener = capa {n} mientras la mantienes; varios toques = la deja activa.", $"Hold = layer {n} while you hold it; several taps = leaves it on.")),
            "OSL" => (code, L.T($"Activa la capa {n} solo para la siguiente tecla.", $"Activates layer {n} only for the next key.")),
            "DF" => (code, L.T($"Hace de la capa {n} la capa base por defecto.", $"Makes layer {n} the default base layer.")),
            "LT" => (L.T($"Espacio / Capa {n}", $"Space / Layer {n}"), L.T($"Toque = Espacio; mantener = capa {n}.", $"Tap = Space; hold = layer {n}.")),
            _ => (label, title),
        };
    }

    [GeneratedRegex(@"^(MO|TG|TO|TT|OSL|DF|LT)\((\d+)")]
    private static partial Regex LayerKeyRegex();

    public static KeycodeCatalog LoadEmbedded()
    {
        using var s = typeof(KeycodeCatalog).Assembly.GetManifestResourceStream("H83Studio.Core.keycodes.json")
            ?? throw new InvalidOperationException("keycodes.json resource missing.");
        using var doc = JsonDocument.Parse(s);
        return new KeycodeCatalog(doc);
    }

    private static readonly KeycodeCatalog?[] ByLanguage = new KeycodeCatalog?[2];

    /// <summary>
    /// The catalog with its labels and explanations in Spanish or English, whatever the interface language
    /// (the picker search accepts both). Built once per language.
    /// </summary>
    public static KeycodeCatalog For(bool english)
    {
        int i = english ? 1 : 0;
        return ByLanguage[i] ?? Interlocked.CompareExchange(ref ByLanguage[i], L.In(english, LoadEmbedded), null) ?? ByLanguage[i]!;
    }

    private int C(string name) => _consts[name];

    /// <summary>Canonical code string for a value, e.g. 0x5221 → "MO(1)", 0x0204 → "LSFT(KC_A)".</summary>
    public string ToCode(ushort value)
    {
        if (_nameByValue.TryGetValue(value, out var named)) return named;
        int v = value;
        string Basic(int kc) => _nameByValue.TryGetValue((ushort)kc, out var n) ? n : $"0x{kc:X2}";

        if (InRange(v, "_QK_MACRO")) return $"MACRO({v - C("_QK_MACRO")})";
        if (InRange(v, "_QK_KB")) return $"CUSTOM({v - C("_QK_KB")})";
        if (InRange(v, "_QK_MOMENTARY")) return $"MO({v - C("_QK_MOMENTARY")})";
        if (InRange(v, "_QK_TOGGLE_LAYER")) return $"TG({v - C("_QK_TOGGLE_LAYER")})";
        if (InRange(v, "_QK_TO")) return $"TO({v - C("_QK_TO")})";
        if (InRange(v, "_QK_DEF_LAYER")) return $"DF({v - C("_QK_DEF_LAYER")})";
        if (InRange(v, "_QK_ONE_SHOT_LAYER")) return $"OSL({v - C("_QK_ONE_SHOT_LAYER")})";
        if (InRange(v, "_QK_LAYER_TAP_TOGGLE")) return $"TT({v - C("_QK_LAYER_TAP_TOGGLE")})";
        if (InRange(v, "_QK_ONE_SHOT_MOD")) return $"OSM({ModsToString(v & 0x1F)})";
        if (InRange(v, "_QK_LAYER_TAP")) return $"LT({(v >> 8) & 0x0F},{Basic(v & 0xFF)})";
        if (InRange(v, "_QK_LAYER_MOD"))
        {
            int layer = (v >> 5) & 0x0F;
            return $"LM({layer},{ModsToString(v & C("_QK_LAYER_MOD_MASK"))})";
        }
        if (InRange(v, "_QK_MOD_TAP")) return $"MT({ModsToString((v >> 8) & 0x1F)},{Basic(v & 0xFF)})";
        if (InRange(v, "_QK_MODS"))
        {
            int mods = (v >> 8) & 0x1F;
            string inner = Basic(v & 0xFF);
            return WrapMods(mods, inner);
        }
        return $"0x{v:X4}";
    }

    /// <summary>Longer explanation of a keycode for tooltips, or null.</summary>
    public string? Explain(ushort value)
    {
        if (_titleByValue.TryGetValue(value, out var t)) return t;
        return _nameByValue.TryGetValue(value, out var n) && _manualTitles.TryGetValue(n, out var m) ? m : null;
    }

    /// <summary>Short label for a key cap.</summary>
    public string ToLabel(ushort value)
    {
        if (_labelByValue.TryGetValue(value, out var label) && (label.Length > 0 || value == 0)) return label;
        var code = ToCode(value);
        return code.StartsWith("KC_", StringComparison.Ordinal) ? code[3..] : code;
    }

    /// <summary>Parses text such as "KC_A", "MO(1)", "LT(2,KC_SPC)", "LCTL(KC_C)", "MT(LCTL|LSFT,KC_A)", "0x7C03".</summary>
    public bool TryParse(string text, out ushort value)
    {
        value = 0;
        text = text.Trim().Replace(" ", "");
        if (text.Length == 0) return false;
        if (_byName.TryGetValue(text, out value)) return true;
        if (_byName.TryGetValue("KC_" + text, out value)) return true;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            ushort.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) return true;

        var m = CallRegex().Match(text);
        if (!m.Success) return false;
        var fn = m.Groups[1].Value.ToUpperInvariant();
        var args = SplitArgs(m.Groups[2].Value);

        int? Layer(string s) => int.TryParse(s, out var n) && n is >= 0 and < 16 ? n : null;
        int r;
        switch (fn)
        {
            case "MO" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_MOMENTARY") + l; break;
            case "TG" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_TOGGLE_LAYER") + l; break;
            case "TO" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_TO") + l; break;
            case "DF" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_DEF_LAYER") + l; break;
            case "OSL" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_ONE_SHOT_LAYER") + l; break;
            case "TT" when args.Length == 1 && Layer(args[0]) is int l: r = C("_QK_LAYER_TAP_TOGGLE") + l; break;
            case "MACRO" when args.Length == 1 && int.TryParse(args[0], out var n) && n is >= 0 and < 128: r = C("_QK_MACRO") + n; break;
            case "CUSTOM" when args.Length == 1 && int.TryParse(args[0], out var n) && n is >= 0 and < 256: r = C("_QK_KB") + n; break;
            case "OSM" when args.Length == 1 && TryParseMods(args[0], out var mods): r = C("_QK_ONE_SHOT_MOD") + mods; break;
            case "LT" when args.Length == 2 && Layer(args[0]) is int l && TryBasic(args[1], out var kc): r = C("_QK_LAYER_TAP") | (l << 8) | kc; break;
            case "LM" when args.Length == 2 && Layer(args[0]) is int l && TryParseMods(args[1], out var mods): r = C("_QK_LAYER_MOD") | (l << 5) | mods; break;
            case "MT" when args.Length == 2 && TryParseMods(args[0], out var mods) && TryBasic(args[1], out var kc): r = C("_QK_MOD_TAP") | (mods << 8) | kc; break;
            default:
                // Modifier wrappers: LCTL(KC_A), S(KC_1), LCTL(LSFT(KC_A)), or mod-tap aliases like LCTL_T(KC_A)
                if (fn.EndsWith("_T") && args.Length == 1 && TryParseMods(fn[..^2], out var tm) && TryBasic(args[0], out var tkc))
                { r = C("_QK_MOD_TAP") | (tm << 8) | tkc; break; }
                if (args.Length == 1 && TryParseMods(fn, out var wm) && TryParse(args[0], out var inner) && inner <= 0x1FFF)
                {
                    int innerMods = (inner >> 8) & 0x1F;
                    if (innerMods != 0 && ((innerMods ^ wm) & 0x10) != 0) return false; // cannot mix left and right mods
                    r = ((wm | innerMods) << 8) | (inner & 0xFF);
                    break;
                }
                return false;
        }
        value = (ushort)r;
        return true;
    }

    private bool TryBasic(string s, out int kc)
    {
        kc = 0;
        if (!TryParse(s, out var v) || v > 0xFF) return false;
        kc = v;
        return true;
    }

    private bool InRange(int v, string name) => v >= C(name) && v <= C(name + "_MAX");

    private static string[] SplitArgs(string s)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            else if (s[i] == ',' && depth == 0) { parts.Add(s[start..i]); start = i + 1; }
        }
        parts.Add(s[start..]);
        return parts.ToArray();
    }

    private static bool TryParseMods(string s, out int mods)
    {
        mods = 0;
        var aliases = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["C"] = 0x01, ["S"] = 0x02, ["A"] = 0x04, ["G"] = 0x08,
            ["CTL"] = 0x01, ["SFT"] = 0x02, ["ALT"] = 0x04, ["GUI"] = 0x08,
            ["MOD_LCTL"] = 0x01, ["MOD_LSFT"] = 0x02, ["MOD_LALT"] = 0x04, ["MOD_LGUI"] = 0x08,
            ["MOD_RCTL"] = 0x11, ["MOD_RSFT"] = 0x12, ["MOD_RALT"] = 0x14, ["MOD_RGUI"] = 0x18,
            ["MOD_MEH"] = 0x07, ["MOD_HYPR"] = 0x0F, ["MEH"] = 0x07, ["HYPR"] = 0x0F,
        };
        foreach (var (name, bits) in ModNames) aliases[name] = bits;
        bool? right = null;
        foreach (var part in s.Split('|'))
        {
            if (!aliases.TryGetValue(part, out var bits)) return false;
            bool isRight = (bits & 0x10) != 0;
            if (right is not null && right != isRight) return false;
            right = isRight;
            mods |= bits;
        }
        return mods != 0;
    }

    private static string ModsToString(int mods)
    {
        bool right = (mods & 0x10) != 0;
        var names = new List<string>();
        string side = right ? "R" : "L";
        if ((mods & 0x01) != 0) names.Add($"MOD_{side}CTL");
        if ((mods & 0x02) != 0) names.Add($"MOD_{side}SFT");
        if ((mods & 0x04) != 0) names.Add($"MOD_{side}ALT");
        if ((mods & 0x08) != 0) names.Add($"MOD_{side}GUI");
        return string.Join("|", names);
    }

    private static string WrapMods(int mods, string inner)
    {
        bool right = (mods & 0x10) != 0;
        string side = right ? "R" : "L";
        var result = inner;
        if ((mods & 0x08) != 0) result = $"{side}GUI({result})";
        if ((mods & 0x04) != 0) result = $"{side}ALT({result})";
        if ((mods & 0x02) != 0) result = $"{side}SFT({result})";
        if ((mods & 0x01) != 0) result = $"{side}CTL({result})";
        return result;
    }

    [GeneratedRegex(@"^([A-Za-z_]+)\((.*)\)$")]
    private static partial Regex CallRegex();
}
