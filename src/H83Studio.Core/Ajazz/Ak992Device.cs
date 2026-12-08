using H83Studio.Core.Diagnostics;
using H83Studio.Core.Hid;

namespace H83Studio.Core.Ajazz;

/// <summary>Information block (command 0x03) of the AK992.</summary>
public sealed record Ak992Info(int KeySlots, int MacroBytes, byte[] Raw)
{
    /// <summary>Byte 5 = key slots, byte 6 = macro space in 128-byte units.</summary>
    public static Ak992Info Parse(byte[] raw) => new(raw[5], raw[6] * 128, raw);
}

/// <summary>
/// Talks to the AK992 configuration interface (MI_01, usage page 0xFF1C). Only the commands in
/// <see cref="Ak992Protocol.AllowedCommands"/> can be sent.
/// </summary>
public sealed class Ak992Device : IDisposable
{
    private readonly IReportChannel _channel;
    private readonly Lock _lock = new();

    public Ak992Device(IReportChannel channel) => _channel = channel;

    public static Ak992Device Open(string path) => new(HidReportChannel.Open(path, Ak992Protocol.ReportSize));

    public void Dispose() => _channel.Dispose();

    /// <summary>Info block as last read by <see cref="ReadInfo"/> (for the diagnostics report).</summary>
    public Ak992Info? Info { get; private set; }

    /// <summary>Sends one packet and returns the reply's data bytes (from byte 8). Every command goes through here, so this is where it is traced.</summary>
    public byte[] Transact(byte command, int offset = 0, ReadOnlySpan<byte> data = default, int length = -1)
    {
        var packet = Ak992Protocol.BuildPacket(command, offset, data, length);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int skipped = 0;
        byte[]? last = null;
        try
        {
            lock (_lock)
            {
                _channel.Write(packet);
                // Other reports (e.g. from another program talking to the keyboard) may arrive: skip what does not echo.
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    var reply = last = _channel.Read();
                    if (!Ak992Protocol.IsReplyTo(reply, command)) { skipped++; continue; }
                    if (Ak992Protocol.IsError(reply))
                        throw new IOException(L.T($"El AK992 rechazó el comando 0x{command:X2} (offset {offset}).", $"The AK992 rejected command 0x{command:X2} (offset {offset})."));
                    HidTrace.Ak992(command, offset, packet[4], packet, reply, skipped, start, null);
                    return reply[8..];
                }
            }
            throw new IOException(L.T($"El AK992 no respondió al comando 0x{command:X2}.", $"The AK992 did not respond to command 0x{command:X2}."));
        }
        catch (Exception ex)
        {
            HidTrace.Ak992(command, offset, packet[4], packet, last, skipped, start, ex);
            throw;
        }
    }

    /// <summary>Reads <paramref name="total"/> bytes of a block in 56-byte pieces.</summary>
    public byte[] ReadBlock(byte command, int total, int baseOffset = 0)
    {
        var result = new byte[total];
        for (int o = 0; o < total; o += Ak992Protocol.MaxBlock)
        {
            int n = Math.Min(Ak992Protocol.MaxBlock, total - o);
            Transact(command, baseOffset + o, length: n).AsSpan(0, n).CopyTo(result.AsSpan(o));
        }
        return result;
    }

    /// <summary>Writes a block in 56-byte pieces inside a begin (0x01) / end (0x02) session, as the official app does.</summary>
    public void WriteBlockInSession(byte command, ReadOnlySpan<byte> data, int baseOffset = 0)
    {
        var copy = data.ToArray();
        // Held for the whole session so the periodic status read (0x1A) never lands between 0x01 and 0x02.
        lock (_sessionLock)
        {
            Transact(Ak992Protocol.CmdBegin);
            for (int o = 0; o < copy.Length; o += Ak992Protocol.MaxBlock)
            {
                int n = Math.Min(Ak992Protocol.MaxBlock, copy.Length - o);
                Transact(command, baseOffset + o, copy.AsSpan(o, n));
            }
            Thread.Sleep(10);
            Transact(Ak992Protocol.CmdEnd);
        }
    }

    private readonly object _sessionLock = new();

    /// <summary>
    /// Reads the 6-byte status record (0x1A, read only, no session). EXPERIMENTAL: meaning unverified, see
    /// <see cref="Ak992Status"/>. Waits for any write session in progress to finish first.
    /// </summary>
    public Ak992Status ReadStatus()
    {
        lock (_sessionLock)
            return Ak992Status.Parse(Transact(Ak992Protocol.CmdReadStatus, 0, length: Ak992Protocol.StatusLength));
    }

    public Ak992Info ReadInfo()
    {
        var d = Transact(Ak992Protocol.CmdInfo, length: 0x22)[..0x22];
        return Info = Ak992Info.Parse(d);
    }

    /// <summary>
    /// Factory keymap. Command 0x07 always returns the factory table, not what 0x09 wrote (verified 2026-12-06),
    /// so the app keeps its own copy of the keys it wrote.
    /// </summary>
    public Ak992Keymap ReadFactoryKeymap(int slots) => Ak992Keymap.FromBytes(ReadBlock(Ak992Protocol.CmdReadKeymap, slots * 3));

    public void WriteKeymap(Ak992Keymap keymap) => WriteBlockInSession(Ak992Protocol.CmdWriteKeymap, keymap.ToBytes());

    /// <summary>Index of the active profile (byte 0 of the lighting area).</summary>
    public int ReadActiveProfile() => Transact(Ak992Protocol.CmdReadLighting, 0, length: 1)[0];

    /// <summary>Lighting record of a profile. Unlike the keymap, this reflects the live state (Fn changes included).</summary>
    public Ak992Lighting ReadLighting(int profile) =>
        Ak992Lighting.FromBytes(ReadBlock(Ak992Protocol.CmdReadLighting, Ak992Lighting.Size, profile * Ak992Lighting.Size));

    public void WriteLighting(int profile, Ak992Lighting lighting) =>
        WriteBlockInSession(Ak992Protocol.CmdWriteLighting, lighting.ToBytes(), profile * Ak992Lighting.Size);

    /// <summary>Colours of one per-key group (live: Fn+~ recording on the keyboard changes them).</summary>
    public Ak992CustomColors ReadCustomColors(int group, int slots) =>
        new(ReadBlock(Ak992Protocol.CmdReadCustomColors, slots * 3, group * Ak992CustomColors.GroupStride));

    /// <summary>Writes one group. The official app sends 0x0B without the 0x01/0x02 session.</summary>
    public void WriteCustomColors(int group, Ak992CustomColors colors)
    {
        if (group is < 0 or >= Ak992CustomColors.GroupCount) throw new ArgumentOutOfRangeException(nameof(group));
        var data = colors.ToBytes();
        int baseOffset = group * Ak992CustomColors.GroupStride;
        for (int o = 0; o < data.Length; o += Ak992Protocol.MaxBlock)
        {
            int n = Math.Min(Ak992Protocol.MaxBlock, data.Length - o);
            Transact(Ak992Protocol.CmdWriteCustomColors, baseOffset + o, data.AsSpan(o, n));
        }
    }

    /// <summary>Uploads every macro at once (0x01, 0x15 blob from offset 0, 0x02).</summary>
    public void WriteMacros(byte[] blob) => WriteBlockInSession(Ak992Protocol.CmdWriteMacros, blob);
}
