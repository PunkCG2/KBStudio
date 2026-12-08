using H83Studio.Core.Keycodes;
using H83Studio.Core.Macros;

namespace H83Studio.Core.Ajazz;

/// <summary>One macro event of the AK992: 4 bytes [delay lo, delay hi, type | 0x80 when pressed, code].</summary>
public readonly record struct Ak992MacroEvent(ushort DelayMs, bool Down, byte Type, byte Code)
{
    public const byte TypeModifier = 0x09; // Code = HID modifier mask
    public const byte TypeKey = 0x0A;      // Code = HID usage
}

/// <summary>
/// Turns the app's macro text (the same syntax as the H83 editor: literal text, {KC_X}, {KC_A,KC_B} combos,
/// {+KC_X}/{-KC_X}, {ms}) into AK992 events, and packs all macros into the 0x15 blob (docs/ak992-protocolo.md §3.5).
/// </summary>
public static class Ak992Macros
{
    public const int SlotCount = 16;
    public const ushort DefaultGapMs = 10;
    private const int HeaderSize = 0x10;

    // US layout: character → (usage, shift).
    private static readonly Dictionary<char, (byte Usage, bool Shift)> Chars = BuildChars();

    private static Dictionary<char, (byte, bool)> BuildChars()
    {
        var d = new Dictionary<char, (byte, bool)>();
        for (int i = 0; i < 26; i++)
        {
            d[(char)('a' + i)] = ((byte)(0x04 + i), false);
            d[(char)('A' + i)] = ((byte)(0x04 + i), true);
        }
        const string digits = "1234567890", shifted = "!@#$%^&*()";
        for (int i = 0; i < 10; i++)
        {
            d[digits[i]] = ((byte)(0x1E + i), false);
            d[shifted[i]] = ((byte)(0x1E + i), true);
        }
        void Pair(char plain, char shift, byte usage) { d[plain] = (usage, false); d[shift] = (usage, true); }
        Pair('-', '_', 0x2D); Pair('=', '+', 0x2E); Pair('[', '{', 0x2F); Pair(']', '}', 0x30); Pair('\\', '|', 0x31);
        Pair(';', ':', 0x33); Pair('\'', '"', 0x34); Pair('`', '~', 0x35); Pair(',', '<', 0x36); Pair('.', '>', 0x37); Pair('/', '?', 0x38);
        d[' '] = (0x2C, false);
        d['\n'] = (0x28, false);
        d['\t'] = (0x2B, false);
        return d;
    }

    /// <summary>Events for one macro. Throws <see cref="FormatException"/> with a message for the user.</summary>
    public static List<Ak992MacroEvent> Compile(string text, KeycodeCatalog catalog)
    {
        var events = new List<Ak992MacroEvent>();
        void Add(bool down, byte type, byte code) => events.Add(new Ak992MacroEvent(DefaultGapMs, down, type, code));
        void Wait(int ms)
        {
            // The delay of an event is the pause after it (as recorded by the official app).
            if (events.Count == 0 || ms <= 0) return;
            var last = events[^1];
            events[^1] = last with { DelayMs = (ushort)Math.Min(ushort.MaxValue, last.DelayMs + ms) };
        }

        foreach (var step in MacroSteps.Parse(text))
        {
            switch (step.Kind)
            {
                case MacroStepKind.Text:
                    foreach (char c in step.Text)
                    {
                        if (!Chars.TryGetValue(c == '\r' ? '\n' : c, out var k))
                            throw new FormatException(L.T($"El AK992 no puede escribir «{c}» en una macro (solo caracteres del teclado inglés).", $"The AK992 cannot type \"{c}\" in a macro (US keyboard characters only)."));
                        if (c == '\r') continue;
                        if (k.Shift) Add(true, Ak992MacroEvent.TypeModifier, 0x02);
                        Add(true, Ak992MacroEvent.TypeKey, k.Usage);
                        Add(false, Ak992MacroEvent.TypeKey, k.Usage);
                        if (k.Shift) Add(false, Ak992MacroEvent.TypeModifier, 0x02);
                    }
                    break;
                case MacroStepKind.Tap:
                    foreach (var e in Press(step.KeyList[0], catalog)) Add(true, e.Type, e.Code);
                    foreach (var e in Press(step.KeyList[0], catalog).AsEnumerable().Reverse()) Add(false, e.Type, e.Code);
                    break;
                case MacroStepKind.Combo:
                    var keys = step.KeyList.SelectMany(k => Press(k, catalog)).ToList();
                    foreach (var e in keys) Add(true, e.Type, e.Code);
                    foreach (var e in keys.AsEnumerable().Reverse()) Add(false, e.Type, e.Code);
                    break;
                case MacroStepKind.Down:
                    foreach (var e in Press(step.KeyList[0], catalog)) Add(true, e.Type, e.Code);
                    break;
                case MacroStepKind.Up:
                    foreach (var e in Press(step.KeyList[0], catalog).AsEnumerable().Reverse()) Add(false, e.Type, e.Code);
                    break;
                case MacroStepKind.Delay:
                    Wait(step.DelayMs);
                    break;
            }
        }
        return events;
    }

    /// <summary>The events that press one key name (a modifier-wrapped key like LCTL(KC_C) gives the modifier first).</summary>
    private static List<(byte Type, byte Code)> Press(string name, KeycodeCatalog catalog)
    {
        if (!catalog.TryParse(name, out var v))
            throw new FormatException(L.T($"Tecla desconocida «{name}».", $"Unknown key \"{name}\"."));
        var result = new List<(byte, byte)>();
        int kc = v;
        if (kc is >= 0x0100 and <= 0x1FFF)
        {
            // QMK mods: bits 0-3 = Ctrl/Shift/Alt/GUI, bit 4 = right-hand versions.
            int mods = (kc >> 8) & 0x0F;
            bool right = ((kc >> 8) & 0x10) != 0;
            for (int b = 0; b < 4; b++)
                if ((mods & (1 << b)) != 0) result.Add((Ak992MacroEvent.TypeModifier, (byte)(1 << (b + (right ? 4 : 0)))));
            kc &= 0xFF;
        }
        if (kc is >= 0xE0 and <= 0xE7) result.Add((Ak992MacroEvent.TypeModifier, (byte)(1 << (kc - 0xE0))));
        else if (kc is >= 0x04 and <= 0xA4) result.Add((Ak992MacroEvent.TypeKey, (byte)kc));
        else throw new FormatException(L.T($"«{catalog.ToLabel(v)}» no se puede usar en una macro del AK992 (solo teclas normales y modificadores).", $"\"{catalog.ToLabel(v)}\" cannot be used in an AK992 macro (only regular keys and modifiers)."));
        return result;
    }

    /// <summary>Bytes the blob takes for these macros (each macro = its event lists).</summary>
    public static int BlobSize(IReadOnlyList<IReadOnlyList<Ak992MacroEvent>> macros) =>
        HeaderSize + 6 * macros.Count + 4 * macros.Sum(m => m.Count);

    /// <summary>The 0x15 blob: AA 55, total length, count, 10 reserved bytes, offsets, then each macro.</summary>
    public static byte[] Build(IReadOnlyList<IReadOnlyList<Ak992MacroEvent>> macros)
    {
        int total = BlobSize(macros);
        if (total > ushort.MaxValue) throw new ArgumentException(L.T("Macros demasiado grandes.", "Macros too large."));
        var b = new byte[total];
        b[0] = 0xAA; b[1] = 0x55;
        b[2] = (byte)total; b[3] = (byte)(total >> 8);
        b[4] = (byte)macros.Count; b[5] = (byte)(macros.Count >> 8);
        int pos = HeaderSize + 2 * macros.Count;
        for (int i = 0; i < macros.Count; i++)
        {
            b[HeaderSize + 2 * i] = (byte)pos;
            b[HeaderSize + 2 * i + 1] = (byte)(pos >> 8);
            var m = macros[i];
            b[pos] = (byte)m.Count; b[pos + 1] = (byte)(m.Count >> 8);
            pos += 4; // count + 2 bytes the official app leaves uninitialised
            foreach (var e in m)
            {
                b[pos] = (byte)e.DelayMs; b[pos + 1] = (byte)(e.DelayMs >> 8);
                b[pos + 2] = (byte)(e.Type | (e.Down ? 0x80 : 0));
                b[pos + 3] = e.Code;
                pos += 4;
            }
        }
        return b;
    }
}
