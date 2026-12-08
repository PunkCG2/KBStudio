using H83Studio.Core.Hid;
using H83Studio.Core.Layout;

namespace H83Studio.Core.Ajazz;

/// <summary>
/// Physical layout of the AJAZZ AK992 (99 keys; the volume knob is not part of the keymap). Positions come from the
/// official app's skin (Skin/XML/DeviceXml/keyboarddevice.xml), adjusted to the drawing in the printed manual; each key is matched to its
/// protocol slot by its factory assignment. In the returned definition Row is 0 and Col is the protocol slot.
/// </summary>
public static class Ak992Layout
{
    public const int SlotCount = 128;

    private sealed record Key(int Slot, string Name, double X, double Y, double W, double H, string? EnglishName = null);

    // Positions follow the drawing in the printed manual (measured from it): 15 u main block, the navigation keys and
    // the numeric pad start 0.55 u to its right, the number row sits 0.375 u below the F row, the arrows drop 0.25 u.
    private const double R1 = 1.375, R2 = 2.375, R3 = 3.375, R4 = 4.375, R5 = 5.375, Pad = 15.55, Arrows = 13.3;

    private static readonly Key[] Keys =
    [
        new(0, "Esc", 0, 0, 1, 1), new(1, "F1", 1, 0, 1, 1), new(2, "F2", 2, 0, 1, 1), new(3, "F3", 3, 0, 1, 1),
        new(4, "F4", 4, 0, 1, 1), new(5, "F5", 5, 0, 1, 1), new(6, "F6", 6, 0, 1, 1), new(7, "F7", 7, 0, 1, 1),
        new(8, "F8", 8, 0, 1, 1), new(9, "F9", 9, 0, 1, 1), new(10, "F10", 10, 0, 1, 1), new(11, "F11", 11, 0, 1, 1),
        new(12, "F12", 12, 0, 1, 1), new(13, "Impr Pant", 13, 0, 1, 1, "PrtSc"), new(101, "Supr", 14, 0, 1, 1, "Del"),
        new(102, "Inicio", Pad, 0, 1, 1, "Home"), new(104, "Re Pág", Pad + 1, 0, 1, 1, "PgUp"), new(105, "Av Pág", Pad + 2, 0, 1, 1, "PgDn"),

        new(14, "`", 0, R1, 1, 1), new(15, "1", 1, R1, 1, 1), new(16, "2", 2, R1, 1, 1), new(17, "3", 3, R1, 1, 1),
        new(18, "4", 4, R1, 1, 1), new(19, "5", 5, R1, 1, 1), new(20, "6", 6, R1, 1, 1), new(21, "7", 7, R1, 1, 1),
        new(22, "8", 8, R1, 1, 1), new(23, "9", 9, R1, 1, 1), new(24, "0", 10, R1, 1, 1), new(25, "-", 11, R1, 1, 1),
        new(26, "=", 12, R1, 1, 1), new(27, "Retroceso", 13, R1, 2, 1, "Backspace"),
        new(84, "Bloq Num", Pad, R1, 1, 1, "Num Lock"), new(85, "Num /", Pad + 1, R1, 1, 1), new(86, "Num *", Pad + 2, R1, 1, 1),
        new(87, "Num -", Pad + 3, R1, 1, 1),

        new(28, "Tab", 0, R2, 1.5, 1), new(29, "Q", 1.5, R2, 1, 1), new(30, "W", 2.5, R2, 1, 1), new(31, "E", 3.5, R2, 1, 1),
        new(32, "R", 4.5, R2, 1, 1), new(33, "T", 5.5, R2, 1, 1), new(34, "Y", 6.5, R2, 1, 1), new(35, "U", 7.5, R2, 1, 1),
        new(36, "I", 8.5, R2, 1, 1), new(37, "O", 9.5, R2, 1, 1), new(38, "P", 10.5, R2, 1, 1), new(39, "[", 11.5, R2, 1, 1),
        new(40, "]", 12.5, R2, 1, 1), new(41, "\\", 13.5, R2, 1.5, 1),
        new(88, "Num 7", Pad, R2, 1, 1), new(89, "Num 8", Pad + 1, R2, 1, 1), new(90, "Num 9", Pad + 2, R2, 1, 1),
        new(94, "Num +", Pad + 3, R2, 1, 2),

        new(42, "Bloq Mayús", 0, R3, 1.75, 1, "Caps Lock"), new(43, "A", 1.75, R3, 1, 1), new(44, "S", 2.75, R3, 1, 1),
        new(45, "D", 3.75, R3, 1, 1), new(46, "F", 4.75, R3, 1, 1), new(47, "G", 5.75, R3, 1, 1), new(48, "H", 6.75, R3, 1, 1),
        new(49, "J", 7.75, R3, 1, 1), new(50, "K", 8.75, R3, 1, 1), new(51, "L", 9.75, R3, 1, 1), new(52, ";", 10.75, R3, 1, 1),
        new(53, "'", 11.75, R3, 1, 1), new(55, "Enter", 12.75, R3, 2.25, 1),
        new(91, "Num 4", Pad, R3, 1, 1), new(92, "Num 5", Pad + 1, R3, 1, 1), new(93, "Num 6", Pad + 2, R3, 1, 1),

        new(56, "Shift", 0, R4, 2.25, 1), new(58, "Z", 2.25, R4, 1, 1), new(59, "X", 3.25, R4, 1, 1), new(60, "C", 4.25, R4, 1, 1),
        new(61, "V", 5.25, R4, 1, 1), new(62, "B", 6.25, R4, 1, 1), new(63, "N", 7.25, R4, 1, 1), new(64, "M", 8.25, R4, 1, 1),
        new(65, ",", 9.25, R4, 1, 1), new(66, ".", 10.25, R4, 1, 1), new(67, "/", 11.25, R4, 1, 1),
        new(69, "Shift der.", 12.25, R4, 1.75, 1, "Right Shift"), new(106, "↑", Arrows + 1, R4 + 0.25, 1, 1),
        new(107, "Num 1", Pad, R4, 1, 1), new(95, "Num 2", Pad + 1, R4, 1, 1), new(96, "Num 3", Pad + 2, R4, 1, 1),
        new(111, "Num Enter", Pad + 3, R4, 1, 2),

        new(70, "Ctrl", 0, R5, 1.25, 1), new(71, "Win", 1.25, R5, 1.25, 1), new(72, "Alt", 2.5, R5, 1.25, 1),
        new(75, "Espacio", 3.75, R5, 6.25, 1, "Space"), new(79, "Alt der.", 10, R5, 1, 1, "Right Alt"), new(80, "Fn", 11, R5, 1, 1),
        new(82, "Ctrl der.", 12, R5, 1, 1, "Right Ctrl"), new(83, "←", Arrows, R5 + 0.25, 1, 1), new(108, "↓", Arrows + 1, R5 + 0.25, 1, 1),
        new(109, "→", Arrows + 2, R5 + 0.25, 1, 1), new(97, "Num 0", Pad + 1, R5, 1, 1), new(110, "Num .", Pad + 2, R5, 1, 1),
    ];

    /// <summary>The volume knob, top right above the numeric pad (drawn only; the keyboard handles it).</summary>
    public static (double X, double Y, double Size) Knob => (Pad + 3, 0, 1);

    /// <summary>Name printed on the physical key in each slot.</summary>
    public static string PhysicalName(int slot) => Keys.FirstOrDefault(k => k.Slot == slot) is { } k ? L.T(k.Name, k.EnglishName ?? k.Name) : $"Slot {slot}";

    public static IEnumerable<int> Slots => Keys.Select(k => k.Slot);

    public static KeyboardDefinition Definition { get; } = new()
    {
        Name = SupportedKeyboard.Ak992.Name,
        VendorId = SupportedKeyboard.Ak992.VendorId,
        ProductId = SupportedKeyboard.Ak992.ProductId,
        Rows = 1,
        Cols = SlotCount,
        Menus = [],
        Keys = Keys.Select(k => new KeyPosition(0, k.Slot, k.X, k.Y, k.W, k.H, null)).ToList(),
    };
}
