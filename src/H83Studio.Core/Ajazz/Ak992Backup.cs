using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;

namespace H83Studio.Core.Ajazz;

/// <summary>
/// A named snapshot of the AK992 (JSON). Binary blocks are stored as hex so the file stays small and readable:
/// <list type="bullet">
/// <item>the keymap is the app's own copy (command 0x07 always returns the factory table);</item>
/// <item>the macros are the app's text copy (the keyboard cannot report them);</item>
/// <item>the lighting record and the three per-key colour groups are read live (0x05 / 0x0A).</item>
/// </list>
/// </summary>
public sealed class Ak992Backup
{
    public string Keyboard { get; set; } = SupportedKeyboard.Ak992.Name;
    public int Version { get; set; } = 1;
    public string? Name { get; set; }
    public DateTime? CreatedAt { get; set; }
    /// <summary>Keymap as hex, 3 bytes per protocol slot (<see cref="Ak992Layout.SlotCount"/> slots).</summary>
    public string Keymap { get; set; } = "";
    /// <summary>Macro text per slot (M0..M15), in the editor's syntax.</summary>
    public List<string> Macros { get; set; } = [];
    /// <summary>Macro names (index → name). Names live on the PC, not on the keyboard.</summary>
    public Dictionary<int, string>? MacroNames { get; set; }
    /// <summary>Lighting record of the active profile as hex (<see cref="Ak992Lighting.Size"/> bytes).</summary>
    public string Lighting { get; set; } = "";
    /// <summary>The three per-key colour groups as hex (RGB per slot).</summary>
    public List<string> CustomColors { get; set; } = [];
    /// <summary>True when the file came from outside this PC (Importar): its contents are shown before restoring.</summary>
    public bool? Imported { get; set; }

    private const int KeymapHexLength = Ak992Layout.SlotCount * 3 * 2;

    /// <summary>Builds a snapshot from the parts the app holds.</summary>
    public static Ak992Backup From(Ak992Keymap keymap, IReadOnlyList<string> macros, Ak992Lighting lighting, IReadOnlyList<Ak992CustomColors> groups) => new()
    {
        Keymap = keymap.ToHex(),
        Macros = macros.Take(Ak992Macros.SlotCount).ToList(),
        Lighting = Convert.ToHexString(lighting.ToBytes()),
        CustomColors = groups.Select(g => Convert.ToHexString(g.ToBytes())).ToList(),
    };

    /// <summary>Reads the live lighting (active profile) and colour groups, and adds the app's keymap and macros.</summary>
    public static Ak992Backup Capture(Ak992Device device, Ak992Keymap keymap, IReadOnlyList<string> macros)
    {
        int profile = device.ReadActiveProfile();
        var lighting = device.ReadLighting(profile);
        var groups = Enumerable.Range(0, Ak992CustomColors.GroupCount).Select(g => device.ReadCustomColors(g, Ak992Layout.SlotCount)).ToList();
        return From(keymap, macros, lighting, groups);
    }

    /// <summary>
    /// Structural check for files from disk (hand-edited or from someone else). Returns a reason when the snapshot
    /// must not be used, or null when it is well formed.
    /// </summary>
    public string? Problem()
    {
        if (Keymap is null || Keymap.Length != KeymapHexLength || !IsHex(Keymap)) return L.T("mapa de teclas ausente o no válido", "key map missing or invalid");
        if (Macros is null || Macros.Count > Ak992Macros.SlotCount || Macros.Any(m => m is null || m.Length > 8192)) return L.T("macros no válidas", "invalid macros");
        if (Lighting is null || Lighting.Length != Ak992Lighting.Size * 2 || !IsHex(Lighting)) return L.T("iluminación ausente o no válida", "lighting missing or invalid");
        if (CustomColors is null || CustomColors.Count != Ak992CustomColors.GroupCount || CustomColors.Any(c => c is null || c.Length != KeymapHexLength || !IsHex(c)))
            return L.T("colores por tecla ausentes o no válidos", "per-key colors missing or invalid");
        if (MacroNames is { } n && (n.Count > 256 || n.Values.Any(v => v is null || v.Length > 200))) return L.T("nombres de macros no válidos", "invalid macro names");
        if (Name is { Length: > 200 }) return L.T("nombre demasiado largo", "name too long");
        return null;
    }

    private static bool IsHex(string s) => s.All(Uri.IsHexDigit);

    /// <summary>
    /// What to review before restoring a snapshot made elsewhere: every non-empty macro, keys that run a macro and keys
    /// bound to an internal keyboard function other than Fn.
    /// </summary>
    public List<string> Sensitive()
    {
        var lines = new List<string>();
        for (int m = 0; m < Macros.Count; m++)
            if (Macros[m].Length > 0) lines.Add($"Macro M{m}: {(Macros[m].Length > 120 ? Macros[m][..120] + "…" : Macros[m])}");
        if (Problem() is null)
        {
            var km = Ak992Keymap.FromHex(Keymap);
            for (int s = 0; s < km.Count; s++)
            {
                var a = km[s];
                if (a.IsMacro) lines.Add(L.T($"Tecla {Ak992Layout.PhysicalName(s)}: macro M{a.B1}, {a.MacroModeText}", $"Key {Ak992Layout.PhysicalName(s)}: macro M{a.B1}, {a.MacroModeText}"));
                else if (a.Type == Ak992Action.TypeFunction && a.B1 != 0x01)
                    lines.Add(L.T($"Tecla {Ak992Layout.PhysicalName(s)}: función interna 0x{a.B1:X2}", $"Key {Ak992Layout.PhysicalName(s)}: internal function 0x{a.B1:X2}"));
            }
        }
        return lines;
    }

    /// <summary>
    /// Parses and compiles everything (throws <see cref="FormatException"/> with a message for the user), so a bad
    /// snapshot changes nothing on the keyboard.
    /// </summary>
    public Ak992RestorePlan Prepare(KeycodeCatalog catalog, int macroBytes)
    {
        if (Problem() is { } problem) throw new FormatException(L.T($"El respaldo no es válido: {problem}.", $"The backup is not valid: {problem}."));
        var macros = Macros.ToList();
        while (macros.Count < Ak992Macros.SlotCount) macros.Add("");
        var compiled = new List<IReadOnlyList<Ak992MacroEvent>>();
        for (int i = 0; i < macros.Count; i++)
        {
            try { compiled.Add(Ak992Macros.Compile(macros[i], catalog)); }
            catch (FormatException ex) { throw new FormatException($"Macro M{i}: {ex.Message}", ex); }
        }
        var blob = Ak992Macros.Build(compiled);
        if (blob.Length > macroBytes)
            throw new FormatException(L.T($"Las macros del respaldo ocupan {blob.Length} bytes y el AK992 solo tiene {macroBytes}.", $"The backup's macros take {blob.Length} bytes and the AK992 only has {macroBytes}."));
        return new Ak992RestorePlan(
            Ak992Keymap.FromHex(Keymap),
            macros,
            blob,
            Ak992Lighting.FromBytes(Convert.FromHexString(Lighting)),
            CustomColors.Select(c => new Ak992CustomColors(Convert.FromHexString(c))).ToList());
    }

    /// <summary>
    /// Copies the editable lighting fields of <paramref name="from"/> (mode, brightness, speed, direction, rainbow,
    /// colour, per-key group) onto <paramref name="live"/>. The system bytes of the live record (NKRO, Win lock,
    /// polling rate, Mac mode...) are kept, as the Lighting tab does.
    /// </summary>
    public static Ak992Lighting MergeLighting(Ak992Lighting live, Ak992Lighting from)
    {
        var r = live.Clone();
        r.Mode = from.Mode;
        r.Brightness = from.Brightness;
        r.Speed = from.Speed;
        r.Direction = from.Direction;
        r.Multicolor = from.Multicolor;
        r.Color = from.Color;
        r.CustomGroup = from.CustomGroup;
        return r;
    }

    /// <summary>
    /// Writes a prepared snapshot through the same commands the tabs use: macros (0x15), keymap (0x09), the three
    /// colour groups (0x0B), then the lighting of the active profile (0x06). Returns the lighting record written.
    /// </summary>
    public static (int Profile, Ak992Lighting Lighting) Restore(Ak992Device device, Ak992RestorePlan plan)
    {
        device.WriteMacros(plan.MacroBlob);
        device.WriteKeymap(plan.Keymap);
        for (int g = 0; g < plan.Colors.Count; g++) device.WriteCustomColors(g, plan.Colors[g]);

        int profile = device.ReadActiveProfile();
        var live = device.ReadLighting(profile);
        var target = MergeLighting(live, plan.Lighting);
        // In per-key mode the keyboard loads a group only when it enters the mode (verified 2026-12-06): step out first.
        if (live.Mode == Ak992Lighting.CustomColorsMode && target.Mode == Ak992Lighting.CustomColorsMode)
        {
            var step = target.Clone();
            step.Mode = 6; // static
            device.WriteLighting(profile, step);
        }
        device.WriteLighting(profile, target);
        return (profile, target);
    }
}

/// <summary>A snapshot parsed and compiled, ready to write.</summary>
public sealed record Ak992RestorePlan(Ak992Keymap Keymap, List<string> Macros, byte[] MacroBlob, Ak992Lighting Lighting, List<Ak992CustomColors> Colors);
