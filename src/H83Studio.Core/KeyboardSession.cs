using System.Text.Json;
using System.Text.Json.Serialization;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Lighting;
using H83Studio.Core.Macros;
using H83Studio.Core.Via;

namespace H83Studio.Core;

public sealed record RgbMatrixState(byte Brightness, byte Effect, byte Speed, byte Hue, byte Saturation);

/// <summary>Backup file format (JSON). Keycodes are stored as text (e.g. "MO(1)") so the file is readable.</summary>
public sealed class KeyboardBackup
{
    public string Keyboard { get; set; } = "";
    public int Version { get; set; } = 1;
    public string? Name { get; set; }
    public DateTime? CreatedAt { get; set; }
    public List<List<string>> Layers { get; set; } = []; // [layer][row*cols+col]
    public List<List<string>> Encoders { get; set; } = []; // [layer][encoder*2 + (cw?1:0)]
    public List<string> Macros { get; set; } = [];
    /// <summary>Per-key colours as "HHSSVV" hex per LED, when the firmware supports them.</summary>
    public List<string>? PerKeyColors { get; set; }
    public bool? PerKeyEnabled { get; set; }
    /// <summary>Key-press reaction as hex "MMHHSSPP" (mode, hue, saturation, speed).</summary>
    public string? PerKeyReaction { get; set; }
    /// <summary>Indicator styles as hex "MMHHSSVV" twice (Caps Lock, battery), when the add-on supports them.</summary>
    public string? PerKeyIndicators { get; set; }
    /// <summary>Layer colour scheme as hex (mode, dim, then h,s,v for layers 0-3), when the add-on supports it.</summary>
    public string? PerKeyLayers { get; set; }
    /// <summary>Macro names (index → name). Names live on the PC, not on the keyboard.</summary>
    public Dictionary<int, string>? MacroNames { get; set; }
    public RgbMatrixState? Lighting { get; set; }
    /// <summary>True when the file came from outside this PC (Importar): its contents are shown before restoring.</summary>
    public bool? Imported { get; set; }

    /// <summary>
    /// Keys and macros worth reviewing before restoring a backup made elsewhere: every non-empty macro, and keys
    /// that run a macro, enter the bootloader or wipe the keyboard's settings.
    /// </summary>
    public List<string> Sensitive(int cols)
    {
        var lines = new List<string>();
        for (int m = 0; m < Macros.Count; m++)
            if (Macros[m].Length > 0) lines.Add($"Macro {m}: {(Macros[m].Length > 120 ? Macros[m][..120] + "…" : Macros[m])}");
        for (int l = 0; l < Layers.Count; l++)
            for (int i = 0; i < Layers[l].Count; i++)
            {
                var k = Layers[l][i];
                if (k.StartsWith("MACRO(", StringComparison.OrdinalIgnoreCase) || k is "RESET" or "QK_BOOT" or "QK_CLEAR_EEPROM" or "EE_CLR")
                    lines.Add(L.T($"Capa {l}, tecla {i / cols},{i % cols}: {k}", $"Layer {l}, key {i / cols},{i % cols}: {k}"));
            }
        return lines;
    }

    /// <summary>
    /// Structural check for files from disk (they may be hand-edited or come from someone else): no null lists or
    /// elements and sane sizes. Returns a reason when the file must not be used, or null when it is well formed.
    /// </summary>
    public string? Problem()
    {
        if (Layers is null || Layers.Count is 0 or > 32) return L.T("capas ausentes o en número no válido", "layers missing or in an invalid number");
        if (Layers.Any(l => l is null || l.Count > 1024 || l.Any(k => k is null || k.Length > 64))) return L.T("capa con datos no válidos", "layer with invalid data");
        if (Encoders is null || Encoders.Count > 32 || Encoders.Any(l => l is null || l.Count > 64 || l.Any(k => k is null || k.Length > 64)))
            return L.T("perilla con datos no válidos", "knob with invalid data");
        if (Macros is null || Macros.Count > 256 || Macros.Any(m => m is null || m.Length > 8192)) return L.T("macros no válidas", "invalid macros");
        if (PerKeyColors is { } c && (c.Count > 256 || c.Any(x => x is null || x.Length != 6 || !IsHex(x)))) return L.T("colores por tecla no válidos", "invalid per-key colors");
        if (!HexOrNull(PerKeyReaction, 2 * Reaction.ByteSize) || !HexOrNull(PerKeyIndicators, 2 * Indicators.ByteSize) || !HexOrNull(PerKeyLayers, 2 * LayerScheme.ByteSize))
            return L.T("ajustes de color por tecla no válidos", "invalid per-key color settings");
        if (MacroNames is { } n && (n.Count > 256 || n.Values.Any(v => v is null || v.Length > 200))) return L.T("nombres de macros no válidos", "invalid macro names");
        if (Name is { Length: > 200 }) return L.T("nombre demasiado largo", "name too long");
        return null;
    }

    private static bool IsHex(string s) => s.All(Uri.IsHexDigit);
    private static bool HexOrNull(string? s, int length) => s is null || (s.Length == length && IsHex(s));
}

/// <summary>Connected keyboard state: definition + cached keymap, encoders, macros and lighting.</summary>
public sealed class KeyboardSession : IDisposable
{
    private readonly ViaClient _via;

    public KeyboardDefinition Definition { get; }
    public KeycodeCatalog Catalog { get; }
    public MacroCodec MacroCodec { get; }
    public int ProtocolVersion { get; private set; }
    public int LayerCount { get; private set; }
    public int MacroCount { get; private set; }
    public int MacroBufferSize { get; private set; }
    public ushort[,,] Keymap { get; private set; } = new ushort[0, 0, 0];
    public ushort[,,] Encoders { get; private set; } = new ushort[0, 0, 2]; // [layer, encoder, ccw=0/cw=1]
    public List<string> Macros { get; private set; } = [];
    public RgbMatrixState? Lighting { get; private set; }

    /// <summary>Per-key colour support reported by the firmware (null = not supported).</summary>
    public PerKeyInfo? PerKey { get; private set; }
    /// <summary>Per-key colours as last read from / written to the keyboard (live values).</summary>
    public Hsv[] PerKeyColors { get; private set; } = [];
    /// <summary>Key-press reaction, when the firmware supports it (factory add-on).</summary>
    public Reaction? PerKeyReaction { get; private set; }
    /// <summary>Caps Lock / battery indicator styles, or null if the firmware add-on predates them (version &lt; 2).</summary>
    public Indicators? PerKeyIndicators { get; private set; }
    /// <summary>Layer colour scheme, or null if the firmware add-on predates it (version &lt; 3).</summary>
    public LayerScheme? PerKeyLayers { get; private set; }

    private KeyboardSession(ViaClient via, KeyboardDefinition definition, KeycodeCatalog catalog)
    {
        _via = via;
        Definition = definition;
        Catalog = catalog;
        MacroCodec = new MacroCodec(catalog);
    }

    /// <summary>Finds and opens the keyboard. Returns null when it is not plugged in.</summary>
    public static KeyboardSession? TryConnect(KeyboardDefinition definition, KeycodeCatalog catalog)
    {
        var path = RawHidDevice.Find(definition.VendorId, definition.ProductId);
        if (path is null) return null;
        var device = RawHidDevice.Open(path);
        device.TraceName = "H83";
        var session = new KeyboardSession(new ViaClient(device), definition, catalog);
        try
        {
            session.Load();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public void Load()
    {
        ProtocolVersion = _via.GetProtocolVersion();
        if (ProtocolVersion < 11)
            throw new ViaException(L.T($"Protocolo VIA {ProtocolVersion} no soportado (se requiere 11 o más).", $"VIA protocol {ProtocolVersion} not supported (11 or later required)."));
        LayerCount = _via.GetLayerCount();
        Keymap = _via.ReadKeymap(LayerCount, Definition.Rows, Definition.Cols);

        int enc = Definition.EncoderCount;
        Encoders = new ushort[LayerCount, enc, 2];
        for (int l = 0; l < LayerCount; l++)
            for (int e = 0; e < enc; e++)
                for (int d = 0; d < 2; d++)
                    Encoders[l, e, d] = _via.GetEncoder(l, e, (d == 1) != Definition.EncoderReversed);

        PerKey = DetectPerKey();
        PerKeyColors = PerKey is null ? [] : ReadPerKeyColors(PerKey.LedCount);
        PerKeyReaction = PerKey is null ? null : ReadReaction();
        PerKeyIndicators = PerKey is { Version: >= 2 } ? ReadIndicators() : null;
        PerKeyLayers = PerKey is { Version: >= 3 } ? ReadLayerScheme() : null;

        MacroCount = _via.GetMacroCount();
        MacroBufferSize = MacroCount > 0 ? _via.GetMacroBufferSize() : 0;
        if (PerKey?.MacroBytes is int limit) MacroBufferSize = Math.Min(MacroBufferSize, limit);
        Macros = MacroCount > 0 ? MacroCodec.Decode(_via.ReadMacroBuffer(MacroBufferSize), MacroCount) : [];

        Lighting = Definition.HasRgbMatrix ? ReadLighting() : null;
        EffectCount = Lighting is null ? 0 : DetectEffectCount(Lighting.Effect);
    }

    /// <summary>
    /// Number of RGB effects the firmware has, including 0 (off). QMK numbers only the effects
    /// compiled into the firmware and clamps out-of-range modes to the last one, so setting 255
    /// and reading back gives the highest index. Live only (not saved); the original is restored.
    /// </summary>
    public int EffectCount { get; private set; }

    private int DetectEffectCount(byte original)
    {
        _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Effect, 255);
        byte max = _via.GetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Effect, 1)[0];
        _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Effect, original);
        return max is 0 or 255 ? 0 : max + 1; // 0 = unknown
    }

    private RgbMatrixState ReadLighting()
    {
        byte Get(byte id) => _via.GetCustomValue(ViaChannel.RgbMatrix, id, 1)[0];
        var color = _via.GetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Color, 2);
        return new RgbMatrixState(Get(ViaChannel.Brightness), Get(ViaChannel.Effect), Get(ViaChannel.EffectSpeed), color[0], color[1]);
    }

    public void SetKey(int layer, int row, int col, ushort keycode)
    {
        _via.SetKeycode(layer, row, col, keycode);
        Keymap[layer, row, col] = keycode;
    }

    public void SetEncoder(int layer, int encoder, bool clockwise, ushort keycode)
    {
        _via.SetEncoder(layer, encoder, clockwise != Definition.EncoderReversed, keycode);
        Encoders[layer, encoder, clockwise ? 1 : 0] = keycode;
    }

    /// <summary>Applies lighting live (not persisted until <see cref="SaveLighting"/>).</summary>
    public void SetLighting(RgbMatrixState s)
    {
        var old = Lighting;
        if (old?.Brightness != s.Brightness) _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Brightness, s.Brightness);
        if (old?.Effect != s.Effect) _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Effect, s.Effect);
        if (old?.Speed != s.Speed) _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.EffectSpeed, s.Speed);
        if (old?.Hue != s.Hue || old?.Saturation != s.Saturation)
            _via.SetCustomValue(ViaChannel.RgbMatrix, ViaChannel.Color, s.Hue, s.Saturation);
        Lighting = s;
    }

    public void SaveLighting() => _via.SaveCustom(ViaChannel.RgbMatrix);

    /// <summary>Asks the firmware to restart into the bootloader. False when the firmware refuses.</summary>
    public bool JumpToBootloader() => _via.JumpToBootloader();

    /// <summary>Encodes and writes all macros. Throws FormatException for invalid text.</summary>
    public int SaveMacros(IReadOnlyList<string> macros)
    {
        var bytes = MacroCodec.Encode(macros);
        _via.WriteMacroBuffer(bytes, MacroBufferSize);
        Macros = macros.ToList();
        return bytes.Length;
    }

    public int MacroBytesFor(IReadOnlyList<string> macros) => MacroCodec.Encode(macros).Length;

    public bool[,] ReadPressedKeys() => _via.GetSwitchMatrixState(Definition.Rows, Definition.Cols, ProtocolVersion);

    public KeyboardBackup CreateBackup()
    {
        var b = new KeyboardBackup { Keyboard = Definition.Name, Macros = Macros.ToList(), Lighting = Lighting };
        if (PerKey is not null)
        {
            b.PerKeyColors = PerKeyColors.Select(c => Convert.ToHexString([c.H, c.S, c.V])).ToList();
            b.PerKeyEnabled = PerKey.Enabled;
            if (PerKeyReaction is { } re) b.PerKeyReaction = Convert.ToHexString(re.ToBytes());
            if (PerKeyIndicators is { } ind) b.PerKeyIndicators = Convert.ToHexString(ind.ToBytes());
            if (PerKeyLayers is { } ls) b.PerKeyLayers = Convert.ToHexString(ls.ToBytes());
        }
        for (int l = 0; l < LayerCount; l++)
        {
            var keys = new List<string>();
            for (int r = 0; r < Definition.Rows; r++)
                for (int c = 0; c < Definition.Cols; c++)
                    keys.Add(Catalog.ToCode(Keymap[l, r, c]));
            b.Layers.Add(keys);
            var enc = new List<string>();
            for (int e = 0; e < Encoders.GetLength(1); e++)
                for (int d = 0; d < 2; d++)
                    enc.Add(Catalog.ToCode(Encoders[l, e, d]));
            b.Encoders.Add(enc);
        }
        return b;
    }

    /// <summary>
    /// Writes a backup to the keyboard (keymap, encoders, macros, lighting, per-key settings).
    /// Everything is parsed and validated first, so a bad file changes nothing on the keyboard.
    /// </summary>
    public void RestoreBackup(KeyboardBackup b)
    {
        int rows = Definition.Rows, cols = Definition.Cols;
        if (b.Problem() is { } problem) throw new FormatException(L.T($"El respaldo no es válido: {problem}.", $"The backup is not valid: {problem}."));
        if (b.Layers.Count != LayerCount || b.Layers.Any(l => l.Count != rows * cols))
            throw new FormatException(L.T("El respaldo no coincide con la matriz/capas de este teclado.", "The backup does not match this keyboard's matrix/layers."));

        ushort Parse(string s) => Catalog.TryParse(s, out var v) ? v : throw new FormatException(L.T($"Keycode inválido '{s}'.", $"Invalid keycode '{s}'."));

        // ── Parse everything (throws before any write) ──
        var map = new ushort[LayerCount, rows, cols];
        for (int l = 0; l < LayerCount; l++)
            for (int i = 0; i < rows * cols; i++)
                map[l, i / cols, i % cols] = Parse(b.Layers[l][i]);
        var encoders = new List<(int Layer, int Encoder, bool Cw, ushort Code)>();
        for (int l = 0; l < Math.Min(LayerCount, b.Encoders.Count); l++)
            for (int e = 0; e < Encoders.GetLength(1); e++)
                for (int d = 0; d < 2; d++)
                {
                    int idx = e * 2 + d;
                    if (idx < b.Encoders[l].Count) encoders.Add((l, e, d == 1, Parse(b.Encoders[l][idx])));
                }
        var macroList = b.Macros.Take(MacroCount).ToList();
        var macroBytes = MacroCodec.Encode(macroList);
        if (macroBytes.Length > MacroBufferSize) throw new FormatException(L.T("Las macros del respaldo no caben en el teclado.", "The backup's macros do not fit in the keyboard."));
        Hsv[]? colors = PerKey is not null && b.PerKeyColors is { } pc ? pc.Take(PerKey.LedCount).Select(ParseHsv).ToArray() : null;
        Reaction? reaction = b.PerKeyReaction is { } rh ? Reaction.FromBytes(Convert.FromHexString(rh)) : null;
        Indicators? indicators = b.PerKeyIndicators is { } ih ? Indicators.FromBytes(Convert.FromHexString(ih)) : null;
        LayerScheme? layers = b.PerKeyLayers is { } lh ? LayerScheme.FromBytes(Convert.FromHexString(lh)) : null;
        if (layers is { Mode: LayerSchemeMode.ByType } && PerKey?.SupportsLayerByType != true)
            layers = layers with { Mode = LayerSchemeMode.PerLayer }; // add-on 3.1 refuses mode 2: keep the scheme on with one colour per layer

        // ── Write ──
        _via.WriteKeymap(map);
        Keymap = map;
        foreach (var (l, e, cw, code) in encoders) SetEncoder(l, e, cw, code);
        if (MacroCount > 0)
        {
            _via.WriteMacroBuffer(macroBytes, MacroBufferSize);
            Macros = macroList;
        }
        if (b.Lighting is not null && Lighting is not null)
        {
            SetLighting(b.Lighting);
            SaveLighting();
        }
        if (colors is not null)
        {
            for (int i = 0; i < colors.Length; i++) PerKeyColors[i] = colors[i];
            WritePerKeyColors(Enumerable.Range(0, colors.Length));
            if (b.PerKeyEnabled is bool on) SetPerKeyEnabled(on);
            if (PerKeyReaction is not null && reaction is { } re) SetReaction(re);
            if (PerKeyIndicators is not null && indicators is { } ind) SetIndicators(ind);
            if (PerKeyLayers is not null && layers is { } ls) SetLayerScheme(ls);
            SavePerKey();
        }
    }

    private static Hsv ParseHsv(string s) =>
        s.Length == 6 && Convert.FromHexString(s) is { Length: 3 } b ? new Hsv(b[0], b[1], b[2]) : throw new FormatException(L.T($"Color inválido '{s}'.", $"Invalid color '{s}'."));

    // ───────────────────────── Per-key colours (VIA custom channel 0) ─────────────────────────

    private const byte PerKeyChannel = PerKeyValue.Channel;
    private const int PerKeyMaxPerPacket = 9;

    private PerKeyInfo? DetectPerKey()
    {
        try
        {
            var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.Info);
            if (r is null || r[0] == 0 || r[1] == 0) return null;
            int? macroBytes = r[3] == (byte)'F' ? r[4] << 8 | r[5] : null;
            int features = r[3] == (byte)'F' && r.Length > 6 ? r[6] : 0;
            return new PerKeyInfo(r[0], Math.Min((int)r[1], LedMap.LedCount), r[2] != 0, (char)r[3], macroBytes, features);
        }
        catch (ViaException) { return null; }
    }

    private Hsv[] ReadPerKeyColors(int count)
    {
        var colors = new Hsv[count];
        for (int start = 0; start < count; start += PerKeyMaxPerPacket)
        {
            int n = Math.Min(PerKeyMaxPerPacket, count - start);
            var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.Colors, (byte)start, (byte)n)
                ?? throw new ViaException(L.T("El teclado no devolvió los colores por tecla.", "The keyboard did not return the per-key colors."));
            int got = Math.Min(r[1], n); // never trust the device's count beyond what was asked (and what fits)
            for (int i = 0; i < got && start + i < count; i++)
                colors[start + i] = new Hsv(r[2 + i * 3], r[3 + i * 3], r[4 + i * 3]);
        }
        return colors;
    }

    /// <summary>Sets colours live (not saved until <see cref="SavePerKey"/>).</summary>
    public void SetPerKeyColor(IEnumerable<int> leds, Hsv color)
    {
        var list = leds.Where(l => l >= 0 && l < PerKeyColors.Length).ToList();
        foreach (var l in list) PerKeyColors[l] = color;
        WritePerKeyColors(list);
    }

    private void WritePerKeyColors(IEnumerable<int> leds)
    {
        if (PerKey is null) throw new InvalidOperationException(L.T("El firmware no admite color por tecla.", "The firmware does not support per-key color."));
        foreach (var (start, count) in LedMap.Runs(leds, PerKeyMaxPerPacket))
        {
            var data = new byte[2 + count * 3];
            data[0] = (byte)start; data[1] = (byte)count;
            for (int i = 0; i < count; i++)
            {
                var c = PerKeyColors[start + i];
                data[2 + i * 3] = c.H; data[3 + i * 3] = c.S; data[4 + i * 3] = c.V;
            }
            if (_via.TryCustom(ViaCommand.CustomSetValue, PerKeyChannel, PerKeyValue.Colors, data) is null)
                throw new ViaException(L.T("El teclado rechazó los colores.", "The keyboard rejected the colors."));
        }
    }

    private Reaction? ReadReaction()
    {
        var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.Reaction);
        return r is null ? null : Reaction.FromBytes(r);
    }

    /// <summary>Sets the key-press reaction live (saved with <see cref="SavePerKey"/>).</summary>
    public void SetReaction(Reaction reaction)
    {
        if (PerKeyReaction is null) throw new InvalidOperationException(L.T("El firmware no admite reacciones al pulsar.", "The firmware does not support reactions on key press."));
        if (_via.TryCustom(ViaCommand.CustomSetValue, PerKeyChannel, PerKeyValue.Reaction, reaction.ToBytes()) is null)
            throw new ViaException(L.T("El teclado rechazó la reacción.", "The keyboard rejected the reaction."));
        PerKeyReaction = reaction;
    }

    private Indicators? ReadIndicators()
    {
        var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.Indicators);
        return r is null ? null : Indicators.FromBytes(r);
    }

    /// <summary>Sets the Caps Lock / battery indicator styles live (saved with <see cref="SavePerKey"/>).</summary>
    public void SetIndicators(Indicators indicators)
    {
        if (PerKeyIndicators is null) throw new InvalidOperationException(L.T("El firmware no admite personalizar los indicadores.", "The firmware does not support customizing the indicators."));
        if (_via.TryCustom(ViaCommand.CustomSetValue, PerKeyChannel, PerKeyValue.Indicators, indicators.ToBytes()) is null)
            throw new ViaException(L.T("El teclado rechazó los indicadores.", "The keyboard rejected the indicators."));
        PerKeyIndicators = indicators;
    }

    private LayerScheme? ReadLayerScheme()
    {
        var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.Layers);
        return r is null ? null : LayerScheme.FromBytes(r);
    }

    /// <summary>Sets the layer colour scheme live (saved with <see cref="SavePerKey"/>).</summary>
    public void SetLayerScheme(LayerScheme scheme)
    {
        if (PerKeyLayers is null) throw new InvalidOperationException(L.T("El firmware no admite el esquema por capas.", "The firmware does not support the layer scheme."));
        if (_via.TryCustom(ViaCommand.CustomSetValue, PerKeyChannel, PerKeyValue.Layers, scheme.ToBytes()) is null)
            throw new ViaException(L.T("El teclado rechazó el esquema por capas.", "The keyboard rejected the layer scheme."));
        PerKeyLayers = scheme;
    }

    /// <summary>Win/Mac switch and held layers, or null when the firmware add-on cannot report them (version &lt; 3).</summary>
    public LayerStateInfo? ReadLayerState()
    {
        if (PerKey is not { Version: >= 3 }) return null;
        var r = _via.TryCustom(ViaCommand.CustomGetValue, PerKeyChannel, PerKeyValue.State);
        return r is null ? null : new LayerStateInfo(r[0], r[1]);
    }

    public void SetPerKeyEnabled(bool enabled)
    {
        if (PerKey is null) throw new InvalidOperationException(L.T("El firmware no admite color por tecla.", "The firmware does not support per-key color."));
        if (_via.TryCustom(ViaCommand.CustomSetValue, PerKeyChannel, PerKeyValue.Enable, (byte)(enabled ? 1 : 0)) is null)
            throw new ViaException(L.T("El teclado rechazó el cambio.", "The keyboard rejected the change."));
        PerKey = PerKey with { Enabled = enabled };
    }

    /// <summary>Stores the current colours and the on/off state in the keyboard's EEPROM.</summary>
    public void SavePerKey()
    {
        if (PerKey is null) throw new InvalidOperationException(L.T("El firmware no admite color por tecla.", "The firmware does not support per-key color."));
        _via.SaveCustom(PerKeyChannel);
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void Dispose() => _via.Dispose();
}
