namespace H83Studio.Core.Ajazz;

/// <summary>
/// The AK992 cannot report which keys are held, so its key tester works backwards from what the keyboard sends to
/// Windows: a scan code (or a Consumer usage for media keys) is turned into a HID usage and looked up in the keymap
/// the app last wrote. Fn and the knob send nothing on their own and cannot be found; two keys that send the same
/// thing are both reported.
/// </summary>
public static class Ak992KeyFinder
{
    /// <summary>HID keyboard usage of a PC/AT set-1 scan code (as Windows Raw Input gives it), or null when unknown.</summary>
    public static byte? UsageOfScanCode(ushort makeCode, bool e0)
    {
        if (e0)
        {
            return makeCode switch
            {
                0x1C => 0x58, // keypad Enter
                0x1D => 0xE4, // right Ctrl
                0x35 => 0x54, // keypad /
                0x37 => 0x46, // Print Screen
                0x38 => 0xE6, // right Alt
                0x47 => 0x4A, // Home
                0x48 => 0x52, // Up
                0x49 => 0x4B, // Page Up
                0x4B => 0x50, // Left
                0x4D => 0x4F, // Right
                0x4F => 0x4D, // End
                0x50 => 0x51, // Down
                0x51 => 0x4E, // Page Down
                0x52 => 0x49, // Insert
                0x53 => 0x4C, // Delete
                0x5B => 0xE3, // left Win
                0x5C => 0xE7, // right Win
                0x5D => 0x65, // Menu
                _ => null,    // includes the fake shifts Windows wraps around Print Screen (E0 2A / E0 36)
            };
        }
        if (makeCode is >= 0x02 and <= 0x0B) return (byte)(0x1E + makeCode - 0x02); // 1 … 0
        if (makeCode is >= 0x3B and <= 0x44) return (byte)(0x3A + makeCode - 0x3B); // F1 … F10
        return makeCode switch
        {
            0x01 => 0x29, 0x0C => 0x2D, 0x0D => 0x2E, 0x0E => 0x2A, 0x0F => 0x2B,
            0x10 => 0x14, 0x11 => 0x1A, 0x12 => 0x08, 0x13 => 0x15, 0x14 => 0x17, 0x15 => 0x1C, 0x16 => 0x18,
            0x17 => 0x0C, 0x18 => 0x12, 0x19 => 0x13, 0x1A => 0x2F, 0x1B => 0x30, 0x1C => 0x28, 0x1D => 0xE0,
            0x1E => 0x04, 0x1F => 0x16, 0x20 => 0x07, 0x21 => 0x09, 0x22 => 0x0A, 0x23 => 0x0B, 0x24 => 0x0D,
            0x25 => 0x0E, 0x26 => 0x0F, 0x27 => 0x33, 0x28 => 0x34, 0x29 => 0x35, 0x2A => 0xE1, 0x2B => 0x31,
            0x2C => 0x1D, 0x2D => 0x1B, 0x2E => 0x06, 0x2F => 0x19, 0x30 => 0x05, 0x31 => 0x11, 0x32 => 0x10,
            0x33 => 0x36, 0x34 => 0x37, 0x35 => 0x38, 0x36 => 0xE5, 0x37 => 0x55, 0x38 => 0xE2, 0x39 => 0x2C,
            0x3A => 0x39, 0x45 => 0x53, 0x46 => 0x47, 0x47 => 0x5F, 0x48 => 0x60, 0x49 => 0x61, 0x4A => 0x56,
            0x4B => 0x5C, 0x4C => 0x5D, 0x4D => 0x5E, 0x4E => 0x57, 0x4F => 0x59, 0x50 => 0x5A, 0x51 => 0x5B,
            0x52 => 0x62, 0x53 => 0x63, 0x56 => 0x64, 0x57 => 0x44, 0x58 => 0x45,
            _ => null,
        };
    }

    /// <summary>Slots whose key sends this keyboard usage: as its main key, or as a modifier assigned on its own.</summary>
    public static IReadOnlyList<int> SlotsForUsage(Ak992Keymap keymap, IEnumerable<int> slots, byte usage)
    {
        byte modBit = usage is >= 0xE0 and <= 0xE7 ? (byte)(1 << (usage - 0xE0)) : (byte)0;
        return slots.Where(s =>
        {
            var a = keymap[s];
            if (!a.IsKey) return false;
            return a.Usage == usage || (modBit != 0 && a.Usage == 0 && (a.Mods & modBit) != 0);
        }).ToList();
    }

    /// <summary>Slots assigned to this Consumer (media) usage.</summary>
    public static IReadOnlyList<int> SlotsForConsumer(Ak992Keymap keymap, IEnumerable<int> slots, ushort usage) =>
        slots.Where(s => keymap[s].Type == Ak992Action.TypeConsumer && keymap[s].ConsumerUsage == usage).ToList();
}
