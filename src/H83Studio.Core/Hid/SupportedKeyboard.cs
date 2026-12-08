namespace H83Studio.Core.Hid;

public enum KeyboardModel { H83Pro, Ak992 }

/// <summary>A keyboard the app can work with, and the HID collection that identifies it.</summary>
public sealed record SupportedKeyboard(
    KeyboardModel Model, string Name, string Detail, ushort VendorId, ushort ProductId, ushort UsagePage, ushort Usage)
{
    public static SupportedKeyboard H83Pro { get; } = new(KeyboardModel.H83Pro, "Hina T Susike H83 Pro", "Inland V83P · VIA",
        0xFFFE, 0x001B, RawHidDevice.ViaUsagePage, RawHidDevice.ViaUsage);

    /// <summary>Configuration channel of the AJAZZ AK992 (Telink, Evision protocol): MI_01, vendor page 0xFF1C.</summary>
    public static SupportedKeyboard Ak992 { get; } = new(KeyboardModel.Ak992, "AJAZZ AK992", L.T("por cable USB", "wired USB"),
        0x320F, 0x50C2, 0xFF1C, 0x92);

    public static IReadOnlyList<SupportedKeyboard> All { get; } = [H83Pro, Ak992];

    /// <summary>Path of this keyboard's configuration interface, or null when it is not connected.</summary>
    public string? Find() => RawHidDevice.Find(VendorId, ProductId, UsagePage, Usage);
}
