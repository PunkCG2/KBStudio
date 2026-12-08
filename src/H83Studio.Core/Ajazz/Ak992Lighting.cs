namespace H83Studio.Core.Ajazz;

/// <summary>
/// One profile's lighting/system record of the AK992 (29 bytes, commands 0x05 / 0x06; docs/ak992-protocolo.md §3.3).
/// Only the lighting bytes (1..8) are editable here; the system bytes (NKRO, Win lock, polling rate, Mac mode...) are
/// carried over unchanged from what the keyboard reported.
/// </summary>
public sealed class Ak992Lighting
{
    public const int Size = 0x1D;
    public const int MaxLevel = 4;
    public const byte CustomColorsMode = 0x13;

    private readonly byte[] _raw;

    private Ak992Lighting(byte[] raw) => _raw = raw;

    public static Ak992Lighting FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size) throw new ArgumentException(L.T($"El bloque de luces mide {Size} bytes.", $"The lighting block must be {Size} bytes long."));
        return new Ak992Lighting(data.ToArray());
    }

    public byte[] ToBytes() => (byte[])_raw.Clone();

    public byte Mode { get => _raw[1]; set => _raw[1] = value; }

    /// <summary>0 (off) .. 4 (brightest).</summary>
    public int Brightness { get => Math.Min((int)_raw[2], MaxLevel); set => _raw[2] = (byte)Math.Clamp(value, 0, MaxLevel); }

    /// <summary>0 (slowest) .. 4 (fastest). The keyboard stores it inverted (4 − speed).</summary>
    public int Speed { get => MaxLevel - Math.Min((int)_raw[3], MaxLevel); set => _raw[3] = (byte)(MaxLevel - Math.Clamp(value, 0, MaxLevel)); }

    /// <summary>Direction / variant of the effect (0 or 1).</summary>
    public byte Direction { get => _raw[4]; set => _raw[4] = value; }

    /// <summary>Rainbow colours instead of the single colour.</summary>
    public bool Multicolor { get => _raw[5] != 0; set => _raw[5] = (byte)(value ? 1 : 0); }

    public (byte R, byte G, byte B) Color
    {
        get => (_raw[6], _raw[7], _raw[8]);
        set { _raw[6] = value.R; _raw[7] = value.G; _raw[8] = value.B; }
    }

    /// <summary>Per-key colour group shown in mode 0x13 (0..2 = Fn+1/2/3).</summary>
    public int CustomGroup { get => _raw[0x19]; set => _raw[0x19] = (byte)Math.Clamp(value, 0, Ak992CustomColors.GroupCount - 1); }

    public Ak992Lighting Clone() => new(ToBytes());

    /// <summary>Effects offered by the official app (value = byte sent to the keyboard).</summary>
    public static readonly (byte Mode, string Name)[] Effects =
    [
        (6, L.T("Estático", "Static")), (5, L.T("Respiración", "Breathing")), (1, L.T("Onda", "Wave")), (2, L.T("Nube", "Cloud")), (3, L.T("Vórtice", "Vortex")), (4, L.T("Mezcla de colores", "Color mix")),
        (7, L.T("Reacción al pulsar", "Reactive")), (8, L.T("Piedra", "Stone")), (9, L.T("Recorrido", "Trail")), (10, L.T("Estrellas", "Stars")), (11, L.T("Fuegos artificiales", "Fireworks")),
        (12, L.T("Rodillo", "Roller")), (13, L.T("Barra de onda", "Wave bar")), (14, L.T("Dibujos", "Patterns")), (15, L.T("Lluvia", "Rain")), (16, L.T("Escaneo", "Scan")), (17, L.T("Ondas cruzadas", "Cross waves")),
        (18, L.T("Velocidad", "Speed")), (CustomColorsMode, L.T("Colores por tecla (grupo Fn+1/2/3)", "Per-key colors (group Fn+1/2/3)")),
    ];

    /// <summary>
    /// Effects that use their own colours, so the colour and rainbow options do nothing: mix colours, fireworks, roll,
    /// cross waves (17), speed (18) and per-key colours. Taken from the official app, which hides those controls for
    /// these modes (table at 0x418190).
    /// </summary>
    public static bool IgnoresColor(byte mode) => mode is 4 or 11 or 12 or 17 or 18 or CustomColorsMode;

    /// <summary>The speed setting has an effect (the official app hides it for static, scan, speed and per-key colours).</summary>
    public static bool UsesSpeed(byte mode) => mode is not (6 or 16 or 18 or CustomColorsMode);

    /// <summary>The direction setting has an effect (official app: wave, cloud, vortex, roll and speed only).</summary>
    public static bool UsesDirection(byte mode) => mode is 1 or 2 or 3 or 12 or 18;

    public static string EffectName(byte mode) =>
        Effects.FirstOrDefault(e => e.Mode == mode).Name ?? $"Efecto {mode}";
}
