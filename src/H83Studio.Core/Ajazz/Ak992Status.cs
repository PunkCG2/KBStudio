namespace H83Studio.Core.Ajazz;

/// <summary>
/// The 6-byte record of command 0x1A (docs/ak992-protocolo.md §3, command table). EXPERIMENTAL: the meaning is not
/// verified on the keyboard. The official app sends <c>resp[8+4]</c> to its UI (WM 0xD01), probably the battery level.
/// <see cref="Ak992Device.Transact"/> returns the reply from byte 8, so that byte is <see cref="Raw"/>[4].
/// </summary>
public sealed class Ak992Status
{
    /// <summary>Index in the payload (reply byte 8 + 4) of the value the official app shows, assumed to be the battery.</summary>
    public const int BatteryIndex = 4;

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
