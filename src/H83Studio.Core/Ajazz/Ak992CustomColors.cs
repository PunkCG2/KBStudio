namespace H83Studio.Core.Ajazz;

/// <summary>
/// One per-key colour group of the AK992 (commands 0x0A / 0x0B): RGB per keymap slot, groups 0x180 bytes apart.
/// Group 0/1/2 = Fn+1 (FPS) / Fn+2 (LOL) / Fn+3 (office). Shown when the lighting mode is 0x13.
/// </summary>
public sealed class Ak992CustomColors
{
    public const int GroupCount = 3;
    public const int GroupStride = 0x180;

    public static readonly string[] GroupNames = [L.T("Grupo 1 · FPS (Fn+1)", "Group 1 · FPS (Fn+1)"), L.T("Grupo 2 · LOL (Fn+2)", "Group 2 · LOL (Fn+2)"), L.T("Grupo 3 · Oficina (Fn+3)", "Group 3 · Office (Fn+3)")];

    private readonly byte[] _rgb;

    public Ak992CustomColors(ReadOnlySpan<byte> rgb)
    {
        if (rgb.Length % 3 != 0) throw new ArgumentException(L.T("Los colores deben medir un múltiplo de 3 bytes.", "The colors must be a multiple of 3 bytes long."));
        _rgb = rgb.ToArray();
    }

    public int Count => _rgb.Length / 3;

    public (byte R, byte G, byte B) this[int slot]
    {
        get => (_rgb[slot * 3], _rgb[slot * 3 + 1], _rgb[slot * 3 + 2]);
        set { _rgb[slot * 3] = value.R; _rgb[slot * 3 + 1] = value.G; _rgb[slot * 3 + 2] = value.B; }
    }

    public byte[] ToBytes() => (byte[])_rgb.Clone();
    public Ak992CustomColors Clone() => new(_rgb);
}
