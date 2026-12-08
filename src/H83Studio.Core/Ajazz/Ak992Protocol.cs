namespace H83Studio.Core.Ajazz;

/// <summary>
/// Frame format of the AJAZZ AK992 configuration channel (Evision protocol, see docs/ak992-protocolo.md).
/// 64-byte reports: [0]=0x04 report id, [1..2] checksum LE, [3] command, [4] length, [5..6] offset LE, [7]=0, data from [8].
/// Checksum = 16-bit sum of bytes 3..63. The reply echoes bytes 0..7; [7]=0xFE/0xFF means error.
/// </summary>
public static class Ak992Protocol
{
    public const int ReportSize = 64;
    public const int MaxBlock = 0x38;
    public const byte ReportId = 0x04;

    public const byte CmdBegin = 0x01;
    public const byte CmdEnd = 0x02;
    public const byte CmdInfo = 0x03;
    public const byte CmdReadLighting = 0x05;
    public const byte CmdWriteLighting = 0x06;
    public const byte CmdReadKeymap = 0x07;
    public const byte CmdWriteKeymap = 0x09;
    public const byte CmdReadCustomColors = 0x0A;
    public const byte CmdWriteCustomColors = 0x0B;
    public const byte CmdWriteMacros = 0x15;
    public const byte CmdReadLedIndex = 0x1B;

    /// <summary>
    /// 6-byte status record (official app: <c>FUN_0047d2f0</c>, offset 0). Read only: <see cref="BuildPacket"/> refuses it with
    /// data, another offset or another length. Meaning unverified (the app passes reply byte 12 to its UI, probably the battery).
    /// </summary>
    public const byte CmdReadStatus = 0x1A;
    public const int StatusLength = 6;

    /// <summary>
    /// Every command this app may send. 0x0D (factory reset), 0x17 and 0x1C (unknown) are deliberately absent:
    /// <see cref="BuildPacket"/> refuses anything not listed here.
    /// </summary>
    public static readonly IReadOnlySet<byte> AllowedCommands = new HashSet<byte>
    {
        CmdBegin, CmdEnd, CmdInfo, CmdReadLighting, CmdWriteLighting, CmdReadKeymap, CmdWriteKeymap, CmdReadCustomColors, CmdWriteCustomColors, CmdWriteMacros, CmdReadLedIndex,
        CmdReadStatus,
    };

    /// <summary>Readable command name for the diagnostics log and the HID trace.</summary>
    public static string CommandName(byte command) => command switch
    {
        CmdBegin => "Begin",
        CmdEnd => "End",
        CmdInfo => "Info",
        CmdReadLighting => "ReadLighting",
        CmdWriteLighting => "WriteLighting",
        CmdReadKeymap => "ReadKeymap",
        CmdWriteKeymap => "WriteKeymap",
        CmdReadCustomColors => "ReadCustomColors",
        CmdWriteCustomColors => "WriteCustomColors",
        CmdWriteMacros => "WriteMacros",
        CmdReadLedIndex => "ReadLedIndex",
        _ => $"0x{command:X2}",
    };

    public static ushort Checksum(ReadOnlySpan<byte> report)
    {
        int sum = 0;
        for (int i = 3; i < ReportSize; i++) sum += report[i];
        return (ushort)sum;
    }

    public static byte[] BuildPacket(byte command, int offset = 0, ReadOnlySpan<byte> data = default, int length = -1)
    {
        if (!AllowedCommands.Contains(command))
            throw new InvalidOperationException(L.T($"Comando 0x{command:X2} no permitido para el AK992.", $"Command 0x{command:X2} is not allowed for the AK992."));
        if (length < 0) length = data.Length;
        if (length > MaxBlock || data.Length > MaxBlock) throw new ArgumentOutOfRangeException(nameof(length));
        if (offset is < 0 or > 0xFFFF) throw new ArgumentOutOfRangeException(nameof(offset));
        if (command == CmdReadStatus && (data.Length != 0 || offset != 0 || length != StatusLength))
            throw new InvalidOperationException(L.T("El comando 0x1A solo se permite como lectura de 6 bytes en el offset 0.", "Command 0x1A is only allowed as a 6-byte read at offset 0."));
        var p = new byte[ReportSize];
        p[0] = ReportId;
        p[3] = command;
        p[4] = (byte)length;
        p[5] = (byte)offset;
        p[6] = (byte)(offset >> 8);
        data.CopyTo(p.AsSpan(8));
        ushort sum = Checksum(p);
        p[1] = (byte)sum;
        p[2] = (byte)(sum >> 8);
        return p;
    }

    /// <summary>True when <paramref name="reply"/> answers <paramref name="command"/>.</summary>
    public static bool IsReplyTo(ReadOnlySpan<byte> reply, byte command) => reply.Length >= 8 && reply[0] == ReportId && reply[3] == command;

    public static bool IsError(ReadOnlySpan<byte> reply) => reply[7] is 0xFE or 0xFF;
}
