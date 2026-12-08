using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using Xunit;

namespace H83Studio.Core.Tests;

/// <summary>AK992 system flags (Win lock 0x15, Mac mode 0x1B, 0x00/0xFF) and the experimental status read (0x1A).</summary>
public class Ak992SystemTests
{
    private sealed class FakeChannel : IReportChannel
    {
        public readonly List<byte[]> Sent = [];
        public Func<byte[], byte[]?> Reply = Echo;

        public static byte[] Echo(byte[] p)
        {
            var r = new byte[64];
            p.AsSpan(0, 8).CopyTo(r);
            return r;
        }

        private byte[]? _pending;

        public void Write(byte[] report)
        {
            Sent.Add(report);
            _pending = Reply(report);
        }

        public byte[] Read()
        {
            var r = _pending ?? throw new TimeoutException();
            _pending = null;
            return r;
        }

        public void Dispose() { }
    }

    // A record as the keyboard reported it on 2026-12-08 (static, byte 0x14 = 0xFF in every state), with the two flags set
    // and recognisable values around them.
    private static byte[] Record(byte winFlag, byte macMode)
    {
        var raw = new byte[Ak992Lighting.Size];
        raw[1] = 0x06; raw[2] = 4; raw[3] = 1; raw[6] = 0xFF;
        raw[0x13] = 0x01; raw[0x14] = 0xFF; raw[0x15] = winFlag; raw[0x16] = 0x02; raw[0x19] = 0x01;
        raw[0x1B] = macMode; raw[0x1C] = 0x07;
        return raw;
    }

    [Fact]
    public void Flags_read_00_and_FF_as_off_and_on()
    {
        var l = Ak992Lighting.FromBytes(Record(0xFF, 0x00));
        Assert.True(l.WinLock);
        Assert.False(l.MacMode);
    }

    [Fact]
    public void Changing_the_flags_touches_only_bytes_0x15_and_0x1B()
    {
        var raw = Record(0x00, 0xFF);
        var l = Ak992Lighting.FromBytes(raw);
        l.WinLock = true;
        l.MacMode = false;
        var b = l.ToBytes();
        Assert.Equal(0xFF, b[0x15]);
        Assert.Equal(0, b[0x1B]);
        for (int i = 0; i < Ak992Lighting.Size; i++)
            if (i is not (Ak992Lighting.WinLockOffset or Ak992Lighting.MacModeOffset))
                Assert.True(raw[i] == b[i], $"byte 0x{i:X2} changed");
    }

    [Fact]
    public void Unknown_values_read_as_undetermined_and_are_kept_until_the_user_picks_one()
    {
        var raw = Record(0x01, 0x02);
        var l = Ak992Lighting.FromBytes(raw);
        Assert.Null(l.WinLock);
        Assert.Null(l.MacMode);

        // Writing null (the UI's undetermined state) or editing the lighting leaves the bytes as read.
        l.WinLock = null;
        l.MacMode = null;
        l.Brightness = 4;
        l.Color = (1, 2, 3);
        var b = l.ToBytes();
        Assert.Equal(0x01, b[0x15]);
        Assert.Equal(0x02, b[0x1B]);

        // Only an explicit choice replaces them.
        l.WinLock = false;
        Assert.Equal(0, l.ToBytes()[0x15]);
        Assert.Equal(0x02, l.ToBytes()[0x1B]);
        Assert.False(l.WinLock);
    }

    [Fact]
    public void Flag_write_goes_through_the_lighting_session_with_the_whole_record()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        var raw = Record(0x00, 0x00);
        var l = Ak992Lighting.FromBytes(raw);
        l.MacMode = true;
        dev.WriteLighting(0, l);

        Assert.Equal(new byte[] { 0x01, 0x06, 0x02 }, ch.Sent.Select(p => p[3]));
        var sent = ch.Sent[1].AsSpan(8, Ak992Lighting.Size).ToArray();
        raw[0x1B] = 0xFF;
        Assert.Equal(raw, sent);
    }

    [Fact]
    public void Status_command_is_allowed_only_as_a_6_byte_read_at_offset_0()
    {
        var p = Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadStatus, 0, length: 6);
        Assert.Equal(new byte[] { 0x04, 0x20, 0x00, 0x1A, 0x06, 0x00, 0x00, 0x00 }, p[..8]);
        Assert.All(p[8..], b => Assert.Equal(0, b));

        Assert.Throws<InvalidOperationException>(() => Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadStatus, 0, [0x01], 6));
        Assert.Throws<InvalidOperationException>(() => Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadStatus, 1, length: 6));
        Assert.Throws<InvalidOperationException>(() => Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadStatus, 0, length: 7));
        Assert.Throws<InvalidOperationException>(() => Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadStatus));
    }

    [Fact]
    public void Dangerous_commands_stay_refused() =>
        Assert.All(new byte[] { 0x0D, 0x17, 0x1C }, c => Assert.DoesNotContain(c, Ak992Protocol.AllowedCommands));

    [Theory]
    [InlineData(80, 80)]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(101, null)]
    [InlineData(0xFF, null)]
    public void Battery_is_byte_0_of_the_payload_only_when_0_to_100(int value, int? expected)
    {
        byte[] payload = [(byte)value, 0x02, 0x12, 0x13, 0x00, 0x15, 0x99, 0x99];
        var s = Ak992Status.Parse(payload);
        Assert.Equal(expected, s.BatteryPercent);
        Assert.Equal(new byte[] { (byte)value, 0x02, 0x12, 0x13, 0x00, 0x15 }, s.Raw);
        Assert.Equal($"{value:X2} 02 12 13 00 15", s.Hex);
    }

    [Fact]
    public void Short_status_payload_is_rejected() =>
        Assert.Throws<ArgumentException>(() => Ak992Status.Parse(new byte[5]));

    [Fact]
    public void Device_reads_status_from_reply_byte_12()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        ch.Reply = p => { var r = FakeChannel.Echo(p); r[8] = 0x64; r[9] = 0x02; return r; }; // as read on the real keyboard
        var s = dev.ReadStatus();

        Assert.Single(ch.Sent); // no 0x01 / 0x02 session around it
        Assert.Equal(0x1A, ch.Sent[0][3]);
        Assert.Equal(100, s.BatteryPercent);
        Assert.Equal("64 02 00 00 00 00", s.Hex);
    }

    [Fact]
    public void Refused_or_silent_status_raises_an_io_error_the_caller_can_swallow()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        ch.Reply = p => { var r = FakeChannel.Echo(p); r[7] = 0xFF; return r; };
        Assert.Throws<IOException>(dev.ReadStatus);
        ch.Reply = _ => null;
        Assert.Throws<TimeoutException>(dev.ReadStatus);
    }
}
