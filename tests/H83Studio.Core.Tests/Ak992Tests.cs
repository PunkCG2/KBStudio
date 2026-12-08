using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using Xunit;

namespace H83Studio.Core.Tests;

public class Ak992Tests
{
    [Fact]
    public void Packets_match_the_ones_verified_on_the_keyboard()
    {
        // Sent to the real AK992 on 2026-12-06 and answered.
        var lighting = Ak992Protocol.BuildPacket(Ak992Protocol.CmdReadLighting, length: 1);
        Assert.Equal(new byte[] { 0x04, 0x06, 0x00, 0x05, 0x01, 0x00, 0x00, 0x00 }, lighting[..8]);
        var info = Ak992Protocol.BuildPacket(Ak992Protocol.CmdInfo, length: 0x22);
        Assert.Equal(new byte[] { 0x04, 0x25, 0x00, 0x03, 0x22, 0x00, 0x00, 0x00 }, info[..8]);
        Assert.All(info[8..], b => Assert.Equal(0, b));
        Assert.Equal(64, info.Length);
    }

    [Fact]
    public void Checksum_covers_offset_and_data()
    {
        var p = Ak992Protocol.BuildPacket(Ak992Protocol.CmdWriteKeymap, 0x0150, [0x20, 0x00, 0x1D]);
        int expected = 0x09 + 3 + 0x50 + 0x01 + 0x20 + 0x1D;
        Assert.Equal(expected, p[1] | p[2] << 8);
    }

    [Theory]
    [InlineData(0x0D)] // factory reset
    [InlineData(0x17)]
    [InlineData(0x1C)]
    public void Dangerous_or_unverified_commands_are_refused(byte command) =>
        Assert.Throws<InvalidOperationException>(() => Ak992Protocol.BuildPacket(command));

    [Fact]
    public void Layout_has_99_distinct_keys_in_range()
    {
        var keys = Ak992Layout.Definition.Keys;
        Assert.Equal(99, keys.Count);
        Assert.Equal(99, keys.Select(k => k.Col).Distinct().Count());
        Assert.All(keys, k => Assert.InRange(k.Col, 0, Ak992Layout.SlotCount - 1));
        // No two keys overlap.
        foreach (var a in keys)
            foreach (var b in keys)
                if (a != b)
                    Assert.False(a.X < b.X + b.Width - 0.01 && b.X < a.X + a.Width - 0.01 &&
                                 a.Y < b.Y + b.Height - 0.01 && b.Y < a.Y + a.Height - 0.01, $"{a.Col} overlaps {b.Col}");
    }

    [Fact]
    public void Keymap_round_trips_and_labels()
    {
        var bytes = new byte[Ak992Layout.SlotCount * 3];
        for (int i = 0; i < Ak992Layout.SlotCount; i++) bytes[i * 3] = 0x20;
        bytes[12 * 3 + 2] = 0x45;                     // F12
        bytes[56 * 3 + 1] = 0x02;                     // Left Shift (modifier only)
        bytes[73 * 3] = 0x30; bytes[73 * 3 + 1] = 0xE2; // Mute
        bytes[80 * 3] = 0xA0; bytes[80 * 3 + 1] = 0x01; // Fn
        var km = Ak992Keymap.FromBytes(bytes);
        Assert.Equal(bytes, km.ToBytes());
        Assert.Equal(km.ToHex(), Ak992Keymap.FromHex(km.ToHex()).ToHex());

        var cat = KeycodeCatalog.Default;
        Assert.Equal("F12", km[12].Label(cat));
        Assert.Equal("Shift", km[56].Label(cat));
        Assert.Equal("Silenciar", km[73].Label(cat));
        Assert.Equal("Fn", km[80].Label(cat));
        Assert.Equal("Ctrl+C", Ak992Action.Key(0x06, 0x01).Label(cat));

        var changed = km.With(12, Ak992Action.Key(0x1D));
        Assert.Equal([12], changed.DiffersFrom(km));
        Assert.Equal(new Ak992Action(0x20, 0, 0x45), km[12]); // original untouched
    }

    private sealed class FakeChannel : IReportChannel
    {
        public readonly List<byte[]> Sent = [];
        public Func<byte[], IEnumerable<byte[]>> Reply = p => [Echo(p)];
        private readonly Queue<byte[]> _pending = new();

        public static byte[] Echo(byte[] p)
        {
            var r = new byte[64];
            p.AsSpan(0, 8).CopyTo(r);
            return r;
        }

        public void Write(byte[] report)
        {
            Sent.Add(report);
            foreach (var r in Reply(report)) _pending.Enqueue(r);
        }

        public byte[] Read() => _pending.Count > 0 ? _pending.Dequeue() : throw new TimeoutException();
        public void Dispose() { }
    }

    [Fact]
    public void Keymap_write_uses_begin_chunks_end()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        var km = Ak992Keymap.FromBytes(new byte[384]);
        dev.WriteKeymap(km);

        Assert.Equal(9, ch.Sent.Count); // 01, 7 × 09, 02
        Assert.Equal(0x01, ch.Sent[0][3]);
        Assert.Equal(0x02, ch.Sent[^1][3]);
        var chunks = ch.Sent.Skip(1).Take(7).ToList();
        Assert.All(chunks, c => Assert.Equal(0x09, c[3]));
        Assert.Equal(new[] { 0, 56, 112, 168, 224, 280, 336 }, chunks.Select(c => c[5] | c[6] << 8));
        Assert.Equal(new[] { 56, 56, 56, 56, 56, 56, 48 }, chunks.Select(c => (int)c[4]));
    }

    [Fact]
    public void Foreign_reports_are_skipped_and_errors_raise()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        ch.Reply = p => [new byte[64], FakeChannel.Echo(p)]; // a stray empty report first
        dev.Transact(Ak992Protocol.CmdInfo, length: 0x22);

        ch.Reply = p => { var r = FakeChannel.Echo(p); r[7] = 0xFF; return [r]; };
        Assert.Throws<IOException>(() => dev.Transact(Ak992Protocol.CmdInfo, length: 0x22));
    }

    [Fact]
    public void Info_parses_key_slots_and_macro_space()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        // Reply bytes observed on the keyboard.
        byte[] data = [0xAA, 0x55, 0x00, 0x00, 0x06, 0x80, 0x18, 0x00, 0x02];
        ch.Reply = p => { var r = FakeChannel.Echo(p); data.CopyTo(r, 8); return [r]; };
        var info = dev.ReadInfo();
        Assert.Equal(128, info.KeySlots);
        Assert.Equal(3072, info.MacroBytes);
    }

    [Fact]
    public void Lighting_record_edits_only_lighting_bytes()
    {
        // Record read from the keyboard: static, red, brightness 3, stored speed 3; 0x14 = FF (system flag).
        byte[] raw = [0x00, 0x06, 0x03, 0x03, 0x00, 0x00, 0xFF, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0x01, 0x02, 0, 0, 0x01, 0, 0x01, 0];
        var l = Ak992Lighting.FromBytes(raw);
        Assert.Equal(6, l.Mode);
        Assert.Equal(3, l.Brightness);
        Assert.Equal(1, l.Speed); // stored inverted
        Assert.Equal(((byte)0xFF, (byte)0, (byte)0), l.Color);

        l.Mode = 1; l.Speed = 4; l.Brightness = 9; l.Color = (1, 2, 3); l.Multicolor = true;
        var b = l.ToBytes();
        Assert.Equal(new byte[] { 0x00, 0x01, 0x04, 0x00, 0x00, 0x01, 1, 2, 3 }, b[..9]);
        Assert.Equal(raw[9..], b[9..]); // system bytes untouched
    }

    [Fact]
    public void Lighting_write_targets_profile_offset_in_a_session()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        dev.WriteLighting(1, Ak992Lighting.FromBytes(new byte[29]));
        Assert.Equal(new byte[] { 0x01, 0x06, 0x02 }, ch.Sent.Select(p => p[3]));
        Assert.Equal(29, ch.Sent[1][4]);
        Assert.Equal(29, ch.Sent[1][5] | ch.Sent[1][6] << 8);
    }

    [Theory]
    [InlineData(6, false)]  // static: uses the colour
    [InlineData(1, false)]  // wave
    [InlineData(4, true)]   // mix colours
    [InlineData(12, true)]  // roll
    [InlineData(18, true)]  // speed
    [InlineData(0x13, true)] // per-key colours
    public void Effects_that_bring_their_own_colours(byte mode, bool ignores) =>
        Assert.Equal(ignores, Ak992Lighting.IgnoresColor(mode));

    [Fact]
    public void Speed_and_direction_follow_the_official_table()
    {
        Assert.False(Ak992Lighting.UsesSpeed(6));   // static
        Assert.True(Ak992Lighting.UsesSpeed(5));    // breathing
        Assert.True(Ak992Lighting.UsesDirection(1)); // wave
        Assert.False(Ak992Lighting.UsesDirection(5));
    }

    [Fact]
    public void Custom_colors_write_group_offset_without_session()
    {
        var ch = new FakeChannel();
        using var dev = new Ak992Device(ch);
        var colors = new Ak992CustomColors(new byte[384]);
        colors[30] = (0xFF, 0x10, 0x20);
        dev.WriteCustomColors(2, colors);
        Assert.Equal(7, ch.Sent.Count);
        Assert.All(ch.Sent, p => Assert.Equal(0x0B, p[3]));
        Assert.Equal(0x300, ch.Sent[0][5] | ch.Sent[0][6] << 8);
        Assert.Equal(new byte[] { 0xFF, 0x10, 0x20 }, ch.Sent[1][(8 + 90 - 56)..(8 + 93 - 56)]); // slot 30 → bytes 90..92, 2nd chunk
        Assert.Throws<ArgumentOutOfRangeException>(() => dev.WriteCustomColors(3, colors));
    }

    [Fact]
    public void Macro_blob_matches_the_one_verified_on_the_keyboard()
    {
        // "hola" with 30 ms after each event: uploaded on 2026-12-06, F12 = 70 00 00 typed "hola".
        var events = new List<Ak992MacroEvent>();
        foreach (byte u in new byte[] { 0x0B, 0x12, 0x0F, 0x04 })
        {
            events.Add(new(30, true, Ak992MacroEvent.TypeKey, u));
            events.Add(new(30, false, Ak992MacroEvent.TypeKey, u));
        }
        var blob = Ak992Macros.Build([events]);
        Assert.Equal(Convert.FromHexString("AA5536000100000000000000000000001200080000001E008A0B1E000A0B1E008A121E000A121E008A0F1E000A0F1E008A041E000A04"), blob);
    }

    [Fact]
    public void Macro_text_compiles_to_key_events()
    {
        var cat = KeycodeCatalog.Default;
        var ev = Ak992Macros.Compile("Hi{50}{KC_ENT}{LCTL(KC_C)}", cat);
        // H: shift down, h down, h up, shift up; i: down/up; enter down/up; ctrl down, c down, c up, ctrl up
        Assert.Equal(12, ev.Count);
        Assert.Equal(new Ak992MacroEvent(10, true, 0x09, 0x02), ev[0]);
        Assert.Equal(new Ak992MacroEvent(10, true, 0x0A, 0x0B), ev[1]);
        Assert.Equal(60, ev[5].DelayMs);           // {50} after "i" up
        Assert.Equal(0x28, ev[6].Code);
        Assert.Equal(new Ak992MacroEvent(10, true, 0x09, 0x01), ev[8]);
        Assert.Equal(new Ak992MacroEvent(10, false, 0x09, 0x01), ev[11]);
        Assert.Throws<FormatException>(() => Ak992Macros.Compile("ñ", cat));
        Assert.Throws<FormatException>(() => Ak992Macros.Compile("{KC_MUTE}", cat));
    }

    [Fact]
    public void Macro_key_actions_encode_modes()
    {
        Assert.Equal(new Ak992Action(0x70, 2, 0), Ak992Action.MacroOnce(2));
        Assert.Equal(new Ak992Action(0x70, 2, 3), Ak992Action.MacroWhileHeldAction(2));
        Assert.Equal(new Ak992Action(0x71, 2, 5), Ak992Action.MacroTimes(2, 5));
        Assert.Equal("M2", Ak992Action.MacroTimes(2, 5).Label(KeycodeCatalog.Default));
    }
}
