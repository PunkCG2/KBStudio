using H83Studio.Core.Keycodes;

namespace H83Studio.Core.Ajazz;

/// <summary>
/// One key slot of the AK992 keymap: 3 bytes [type, b1, b2] (see docs/ak992-protocolo.md §3.2).
/// 0x20 = keyboard key (b1 = modifier mask, b2 = HID usage); 0x30 = Consumer usage (b1 low, b2 high);
/// 0x10 = mouse button (b1 = button bit); 0x40 = system control (b1 = power off / sleep / wake);
/// 0xA0 = firmware function (0x01 = Fn).
/// </summary>
public readonly record struct Ak992Action(byte Type, byte B1, byte B2)
{
    public const byte TypeKey = 0x20;
    public const byte TypeConsumer = 0x30;
    // Mouse buttons (0x10) and system control (0x40): encoding taken from the official app's tables
    // (docs/ak992-protocolo.md §3.2). Seen in the official app but never tested on this keyboard.
    public const byte TypeMouse = 0x10;      // b1 = button bit, b2 = 0
    public const byte TypeSystem = 0x40;     // b1 = 01 power off / 02 sleep / 04 wake, b2 = 0
    public const byte TypeFunction = 0xA0;
    public const byte TypeMacro = 0x70;        // b1 = macro, b2 = 0 once / 3 repeat while held (verified 2026-12-06)
    public const byte TypeMacroTimes = 0x71;   // b1 = macro, b2 = number of runs
    public const byte MacroWhileHeld = 3;

    public static Ak992Action None => new(TypeKey, 0, 0);
    public static Ak992Action Fn => new(TypeFunction, 0x01, 0);
    public static Ak992Action Key(byte usage, byte mods = 0) => new(TypeKey, mods, usage);
    public static Ak992Action Consumer(ushort usage) => new(TypeConsumer, (byte)usage, (byte)(usage >> 8));
    /// <summary>Mouse button: 0x01 left, 0x02 right, 0x04 middle, 0x08 back, 0x10 forward (untested on the keyboard).</summary>
    public static Ak992Action Mouse(byte button) => new(TypeMouse, button, 0);
    /// <summary>System control: 0x01 power off, 0x02 sleep, 0x04 wake (untested on the keyboard).</summary>
    public static Ak992Action SystemControl(byte code) => new(TypeSystem, code, 0);

    public static Ak992Action MacroOnce(int index) => new(TypeMacro, (byte)index, 0);
    public static Ak992Action MacroWhileHeldAction(int index) => new(TypeMacro, (byte)index, MacroWhileHeld);
    public static Ak992Action MacroTimes(int index, int times) => new(TypeMacroTimes, (byte)index, (byte)Math.Clamp(times, 1, 255));

    public bool IsMacro => Type is TypeMacro or TypeMacroTimes;

    /// <summary>"una vez", "mientras se mantiene" or "N veces".</summary>
    public string MacroModeText => Type == TypeMacroTimes && B2 > 1 ? L.T($"{B2} veces", $"{B2} times")
        : Type == TypeMacro && B2 == MacroWhileHeld ? L.T("mientras se mantiene", "while held") : L.T("una vez", "once");

    public bool IsKey => Type is TypeKey or 0x00;
    public byte Mods => IsKey ? B1 : (byte)0;
    public byte Usage => IsKey ? B2 : (byte)0;
    public ushort ConsumerUsage => (ushort)(B1 | B2 << 8);

    public override string ToString() => $"{Type:X2} {B1:X2} {B2:X2}";

    // The name tables are properties, not fields, so L.In / L.Both can build them in either language (picker search).

    // HID modifier bits (byte 0 of a boot keyboard report).
    public static (byte Bit, string Name)[] ModifierNames =>
    [
        (0x01, "Ctrl"), (0x02, "Shift"), (0x04, "Alt"), (0x08, "Win"),
        (0x10, L.T("Ctrl der.", "Right Ctrl")), (0x20, L.T("Shift der.", "Right Shift")), (0x40, L.T("Alt der.", "Right Alt")), (0x80, L.T("Win der.", "Right Win")),
    ];

    /// <summary>Consumer usages offered by the official app (its "multimedia" list).</summary>
    public static (ushort Usage, string Name)[] ConsumerNames =>
    [
        (0x00E2, L.T("Silenciar", "Mute")), (0x00E9, L.T("Subir volumen", "Volume up")), (0x00EA, L.T("Bajar volumen", "Volume down")),
        (0x00CD, L.T("Reproducir / pausa", "Play / pause")), (0x00B7, L.T("Detener", "Stop")), (0x00B6, L.T("Pista anterior", "Previous track")), (0x00B5, L.T("Pista siguiente", "Next track")),
        (0x0183, L.T("Reproductor", "Media player")), (0x018A, L.T("Correo", "Mail")), (0x0192, L.T("Calculadora", "Calculator")), (0x0194, L.T("Mi PC", "My Computer")),
        (0x0223, L.T("Web: inicio", "Web: home")), (0x0224, L.T("Web: atrás", "Web: back")), (0x0225, L.T("Web: adelante", "Web: forward")), (0x0226, L.T("Web: detener", "Web: stop")),
        (0x0227, L.T("Web: recargar", "Web: refresh")), (0x022A, L.T("Web: favoritos", "Web: favorites")), (0x0221, L.T("Web: buscar", "Web: search")),
    ];

    /// <summary>Mouse buttons of type 0x10 (official app's list; untested on this keyboard).</summary>
    public static (byte Button, string Name)[] MouseButtonNames =>
    [
        (0x01, L.T("Clic izquierdo", "Left click")), (0x02, L.T("Clic derecho", "Right click")), (0x04, L.T("Clic central", "Middle click")),
        (0x08, L.T("Ratón: atrás", "Mouse: back")), (0x10, L.T("Ratón: adelante", "Mouse: forward")),
    ];

    /// <summary>System controls of type 0x40 (official app's list; untested on this keyboard).</summary>
    public static (byte Code, string Name)[] SystemNames =>
    [
        (0x01, L.T("Apagar", "Power off")), (0x02, L.T("Suspender", "Sleep")), (0x04, L.T("Despertar", "Wake up")),
    ];

    /// <summary>Short label for a key cap.</summary>
    public string Label(KeycodeCatalog catalog)
    {
        if (IsKey)
        {
            byte mask = B1;
            string mods = string.Join("+", ModifierNames.Where(m => (mask & m.Bit) != 0).Select(m => m.Name));
            if (B2 == 0) return mods.Length == 0 ? "" : mods;
            string key = catalog.ToLabel(B2);
            return mods.Length == 0 ? key : $"{mods}+{key}";
        }
        if (Type == TypeConsumer)
        {
            foreach (var (u, n) in ConsumerNames) if (u == ConsumerUsage) return n;
            return L.T($"Multimedia 0x{ConsumerUsage:X4}", $"Media 0x{ConsumerUsage:X4}");
        }
        if (Type == TypeMouse)
        {
            foreach (var (b, n) in MouseButtonNames) if (b == B1) return n;
            return L.T($"Ratón 0x{B1:X2}", $"Mouse 0x{B1:X2}");
        }
        if (Type == TypeSystem)
        {
            foreach (var (c, n) in SystemNames) if (c == B1) return n;
            return L.T($"Sistema 0x{B1:X2}", $"System 0x{B1:X2}");
        }
        if (Type == TypeFunction) return B1 == 0x01 ? "Fn" : L.T($"Función 0x{B1:X2}", $"Function 0x{B1:X2}");
        if (IsMacro) return $"M{B1}";
        return ToString();
    }

    /// <summary>Longer text for tooltips.</summary>
    public string Describe(KeycodeCatalog catalog)
    {
        string label = Label(catalog);
        if (IsKey && B1 == 0 && B2 == 0) return L.T("Sin función (la tecla no hace nada)", "No function (the key does nothing)");
        if (Type == TypeFunction && B1 != 0x01) return L.T($"{label}: función interna del teclado ({this})", $"{label}: internal keyboard function ({this})");
        if (IsMacro) return L.T($"Macro M{B1}, {MacroModeText}  ({this})", $"Macro M{B1}, {MacroModeText}  ({this})");
        if (Type == TypeMouse) return L.T($"{label}: botón de ratón, sin probar en este teclado  ({this})", $"{label}: mouse button, untested on this keyboard  ({this})");
        if (Type == TypeSystem) return L.T($"{label}: orden de sistema, sin probar en este teclado  ({this})", $"{label}: system command, untested on this keyboard  ({this})");
        return $"{label}  ({this})";
    }
}

/// <summary>The AK992 keymap: one <see cref="Ak992Action"/> per protocol slot (128 on the AK992).</summary>
public sealed class Ak992Keymap
{
    private readonly Ak992Action[] _slots;

    private Ak992Keymap(Ak992Action[] slots) => _slots = slots;

    public int Count => _slots.Length;
    public Ak992Action this[int slot] => _slots[slot];

    public static Ak992Keymap FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length % 3 != 0) throw new ArgumentException(L.T("El keymap debe medir un múltiplo de 3 bytes.", "The keymap must be a multiple of 3 bytes long."));
        var slots = new Ak992Action[data.Length / 3];
        for (int i = 0; i < slots.Length; i++) slots[i] = new Ak992Action(data[i * 3], data[i * 3 + 1], data[i * 3 + 2]);
        return new Ak992Keymap(slots);
    }

    public byte[] ToBytes()
    {
        var b = new byte[_slots.Length * 3];
        for (int i = 0; i < _slots.Length; i++)
        {
            b[i * 3] = _slots[i].Type;
            b[i * 3 + 1] = _slots[i].B1;
            b[i * 3 + 2] = _slots[i].B2;
        }
        return b;
    }

    public Ak992Keymap With(int slot, Ak992Action action)
    {
        var copy = (Ak992Action[])_slots.Clone();
        copy[slot] = action;
        return new Ak992Keymap(copy);
    }

    /// <summary>Slots whose action differs from <paramref name="other"/>.</summary>
    public IEnumerable<int> DiffersFrom(Ak992Keymap other) =>
        Enumerable.Range(0, Math.Min(Count, other.Count)).Where(i => _slots[i] != other._slots[i]);

    public string ToHex() => Convert.ToHexString(ToBytes());
    public static Ak992Keymap FromHex(string hex) => FromBytes(Convert.FromHexString(hex));
}
