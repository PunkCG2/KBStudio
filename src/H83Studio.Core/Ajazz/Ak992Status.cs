namespace H83Studio.Core.Ajazz;

/// <summary>
/// The 6-byte record of command 0x1A (docs/ak992-protocol.md §3, command table). EXPERIMENTAL. Read live on 2026-12-08
/// over the cable: <c>64 02 00 00 00 00</c>. Byte 0 = 0x64 (100) is taken as the battery level; byte 4, which the notes
/// derived from the official app (<c>resp[8+4]</c>), is 0. Byte 1 (2) is probably the connection mode. The keyboard's own
/// battery display (Fn+Backspace) shows nothing over the cable, so the level could not be cross-checked yet.
/// </summary>
public sealed class Ak992Status
{
    /// <summary>Index in the payload (the reply from byte 8) of the value taken as the battery level.</summary>
    public const int BatteryIndex = 0;

    private readonly byte[] _raw;

    private Ak992Status(byte[] raw) => _raw = raw;

    /// <summary>Takes the first 6 bytes of a 0x1A reply payload (the bytes from reply[8]).</summary>
    public static Ak992Status Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < Ak992Protocol.StatusLength)
            throw new ArgumentException(L.T($"El estado del AK992 mide {Ak992Protocol.StatusLength} bytes.", $"The AK992 status must be {Ak992Protocol.StatusLength} bytes long."));
        return new Ak992Status(payload[..Ak992Protocol.StatusLength].ToArray());
    }

    /// <summary>The 6 bytes as read, kept so a live test can see them.</summary>
    public byte[] Raw => (byte[])_raw.Clone();

    /// <summary>Battery percentage, or null when the byte is outside 0..100 (then it is not a percentage). Unverified.</summary>
    public int? BatteryPercent => _raw[BatteryIndex] <= 100 ? _raw[BatteryIndex] : null;

    /// <summary>The raw bytes as "00 11 22 33 44 55".</summary>
    public string Hex => string.Join(" ", _raw.Select(b => b.ToString("X2")));
}
