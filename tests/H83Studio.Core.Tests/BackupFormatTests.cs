using System.Text.Json;
using System.Text.Json.Nodes;
using H83Studio.Core.Ajazz;
using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Via;

namespace H83Studio.Core.Tests;

public class BackupFormatTests
{
    private static readonly KeyboardDefinition Def = KeyboardDefinition.H83Pro;
    private static readonly KeycodeCatalog Cat = KeycodeCatalog.Default;

    private static KeyboardBackup H83Backup()
    {
        int keys = Def.Rows * Def.Cols;
        var b = new KeyboardBackup { Keyboard = Def.Name, Name = "Prueba", CreatedAt = new DateTime(2026, 12, 8, 10, 0, 0) };
        b.Layers.Add(Enumerable.Range(0, keys).Select(i => i == 0 ? "KC_ESC" : i == 1 ? "MO(1)" : i == 2 ? "LCTL(KC_C)" : "KC_A").ToList());
        b.Layers.Add(Enumerable.Range(0, keys).Select(i => i == 0 ? "MACRO(0)" : "KC_TRNS").ToList());
        b.Encoders.Add(["KC_VOLD", "KC_VOLU"]);
        b.Encoders.Add(["KC_TRNS", "KC_TRNS"]);
        b.Macros.AddRange(["hola{KC_ENT}", "{KC_LCTL,KC_C}{100}{+KC_LSFT}x{-KC_LSFT}", ""]);
        b.Lighting = new RgbMatrixState(200, 3, 128, 10, 255);
        return b;
    }

    private static Ak992Backup AkBackup()
    {
        var km = Ak992Keymap.FromBytes(new byte[Ak992Layout.SlotCount * 3]).With(12, Ak992Action.MacroOnce(1)).With(13, Ak992Action.Key(0x1D));
        var light = Ak992Lighting.FromBytes(Enumerable.Range(0, Ak992Lighting.Size).Select(i => (byte)i).ToArray());
        var groups = Enumerable.Range(0, 3).Select(g => new Ak992CustomColors(Enumerable.Repeat((byte)(g + 1), Ak992Layout.SlotCount * 3).ToArray())).ToList();
        var b = Ak992Backup.From(km, ["", "hola"], light, groups);
        b.Name = "AK";
        return b;
    }

    // ───────────── .kbs ─────────────

    [Fact]
    public void Kbs_round_trips_the_H83()
    {
        var original = H83Backup();
        var json = KbsFile.Write(original);
        Assert.True(KbsFile.LooksLikeKbs(json));
        Assert.Equal(KeyboardModel.H83Pro, KbsFile.ReadModel(json));
        var root = JsonNode.Parse(json)!;
        Assert.Equal("kbstudio-backup", (string?)root["format"]);
        Assert.Equal(1, (int?)root["formatVersion"]);
        Assert.Equal("h83pro", (string?)root["model"]);

        var back = KbsFile.ReadH83(json);
        Assert.Equal(JsonSerializer.Serialize(original, KeyboardSession.JsonOptions), JsonSerializer.Serialize(back, KeyboardSession.JsonOptions));
    }

    [Fact]
    public void Kbs_round_trips_the_AK992()
    {
        var original = AkBackup();
        var json = KbsFile.Write(original);
        Assert.Equal(KeyboardModel.Ak992, KbsFile.ReadModel(json));
        var back = KbsFile.ReadAk992(json);
        Assert.NotNull(back.CreatedAt); // taken from the envelope when the payload has none
        original.CreatedAt = back.CreatedAt;
        Assert.Equal(JsonSerializer.Serialize(original, KeyboardSession.JsonOptions), JsonSerializer.Serialize(back, KeyboardSession.JsonOptions));
    }

    [Fact]
    public void Kbs_refuses_the_other_model()
    {
        var ex = Assert.Throws<FormatException>(() => KbsFile.ReadAk992(KbsFile.Write(H83Backup())));
        Assert.Contains(SupportedKeyboard.H83Pro.Name, ex.Message);
        Assert.Throws<FormatException>(() => KbsFile.ReadH83(KbsFile.Write(AkBackup())));
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"format":"otra-cosa","formatVersion":1,"model":"h83pro","payload":{}}""")]
    [InlineData("""{"format":"kbstudio-backup","model":"h83pro","payload":{}}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":2,"model":"h83pro","payload":{}}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":1,"model":"teclado-x","payload":{}}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":1,"model":"h83pro"}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":1,"model":"h83pro","payload":{}}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":1,"model":"h83pro","payload":{"layers":[["KC_A",null]]}}""")]
    [InlineData("""{"format":"kbstudio-backup","formatVersion":1,"model":"h83pro","payload":{"layers":"x"}}""")]
    public void Kbs_refuses_malformed_files(string json) => Assert.Throws<FormatException>(() => KbsFile.ReadH83(json));

    [Fact]
    public void Kbs_refuses_a_malformed_AK992_payload()
    {
        var node = JsonNode.Parse(KbsFile.Write(AkBackup()))!;
        node["payload"]!["keymap"] = "00";
        Assert.Throws<FormatException>(() => KbsFile.ReadAk992(node.ToJsonString()));
        node = JsonNode.Parse(KbsFile.Write(AkBackup()))!;
        node["payload"]!["customColors"]!.AsArray().RemoveAt(0);
        Assert.Throws<FormatException>(() => KbsFile.ReadAk992(node.ToJsonString()));
    }

    [Fact]
    public void Kbs_ignores_unknown_fields()
    {
        var node = JsonNode.Parse(KbsFile.Write(H83Backup()))!;
        node["extra"] = 1;
        node["payload"]!["somethingNew"] = "x";
        Assert.Equal("Prueba", KbsFile.ReadH83(node.ToJsonString()).Name);
    }

    // ───────────── AK992 snapshot ─────────────

    [Fact]
    public void Ak992_backup_validation()
    {
        Assert.Null(AkBackup().Problem());
        var b = AkBackup(); b.Lighting = "00"; Assert.NotNull(b.Problem());
        b = AkBackup(); b.Keymap = new string('Z', Ak992Layout.SlotCount * 6); Assert.NotNull(b.Problem());
        b = AkBackup(); b.Macros = [.. Enumerable.Repeat("", 17)]; Assert.NotNull(b.Problem());
        b = AkBackup(); b.Macros = [null!]; Assert.NotNull(b.Problem());
        b = AkBackup(); b.CustomColors = [null!, null!, null!]; Assert.NotNull(b.Problem());
        b = AkBackup(); b.MacroNames = new() { [0] = null! }; Assert.NotNull(b.Problem());
    }

    [Fact]
    public void Ak992_sensitive_lists_macros_and_macro_keys()
    {
        var lines = AkBackup().Sensitive();
        Assert.Contains(lines, l => l.StartsWith("Macro M1: hola"));
        Assert.Contains(lines, l => l.Contains("M1") && l.Contains(Ak992Layout.PhysicalName(12)));
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void Ak992_prepare_compiles_and_checks_space()
    {
        var plan = AkBackup().Prepare(Cat, 3072);
        Assert.Equal(Ak992Macros.SlotCount, plan.Macros.Count);
        Assert.Equal(0xAA, plan.MacroBlob[0]);
        Assert.Equal(3, plan.Colors.Count);
        Assert.Equal(Ak992Action.MacroOnce(1), plan.Keymap[12]);
        Assert.Throws<FormatException>(() => AkBackup().Prepare(Cat, 10));
        var bad = AkBackup(); bad.Macros = ["ñ"];
        Assert.Throws<FormatException>(() => bad.Prepare(Cat, 3072));
    }

    [Fact]
    public void Ak992_lighting_merge_keeps_system_bytes()
    {
        var live = Ak992Lighting.FromBytes(Enumerable.Repeat((byte)0x77, Ak992Lighting.Size).ToArray());
        var from = Ak992Lighting.FromBytes(new byte[Ak992Lighting.Size]);
        from.Mode = 5; from.Brightness = 3; from.Speed = 1; from.Color = (1, 2, 3); from.CustomGroup = 2; from.Multicolor = true;
        var merged = Ak992Backup.MergeLighting(live, from).ToBytes();
        Assert.Equal(5, merged[1]);
        Assert.Equal(3, merged[2]);
        Assert.Equal(new byte[] { 1, 2, 3 }, merged[6..9]);
        Assert.Equal(2, merged[0x19]);
        Assert.Equal(0x77, merged[0]);     // active profile byte
        Assert.Equal(0x77, merged[0x10]);  // system byte
    }

    [Fact]
    public void Ak992_restore_writes_through_the_known_commands()
    {
        var ch = new RecordingChannel();
        using var dev = new Ak992Device(ch);
        var plan = AkBackup().Prepare(Cat, 3072);
        Ak992Backup.Restore(dev, plan);
        var commands = ch.Sent.Select(p => p[3]).Distinct().ToList();
        Assert.All(commands, c => Assert.Contains(c, Ak992Protocol.AllowedCommands));
        Assert.Contains((byte)0x15, commands);
        Assert.Contains((byte)0x09, commands);
        Assert.Contains((byte)0x0B, commands);
        Assert.Contains((byte)0x06, commands);
        Assert.Equal(0x06, ch.Sent.Where(p => p[3] != 0x02).Last()[3]); // lighting goes last
    }

    [Fact]
    public void Ak992_restore_steps_out_of_per_key_mode_before_reentering_it()
    {
        var ch = new RecordingChannel { LiveMode = Ak992Lighting.CustomColorsMode };
        using var dev = new Ak992Device(ch);
        var b = AkBackup();
        var light = Ak992Lighting.FromBytes(Convert.FromHexString(b.Lighting));
        light.Mode = Ak992Lighting.CustomColorsMode;
        light.CustomGroup = 1;
        b.Lighting = Convert.ToHexString(light.ToBytes());

        Ak992Backup.Restore(dev, b.Prepare(Cat, 3072));
        var modes = ch.Sent.Where(p => p[3] == 0x06).Select(p => p[8 + 1]).ToList();
        Assert.Equal(new byte[] { 6, Ak992Lighting.CustomColorsMode }, modes);
    }

    private sealed class RecordingChannel : IReportChannel
    {
        public readonly List<byte[]> Sent = [];
        public byte LiveMode;
        private readonly Queue<byte[]> _pending = new();
        public void Write(byte[] report)
        {
            Sent.Add(report);
            var r = new byte[64];
            report.AsSpan(0, 8).CopyTo(r);
            if (report[3] == 0x05) r[8 + 1] = LiveMode; // lighting record of profile 0: byte 1 = mode
            _pending.Enqueue(r);
        }
        public byte[] Read() => _pending.Dequeue();
        public void Dispose() { }
    }

    // ───────────── VIA layout file ─────────────

    [Fact]
    public void Via_round_trips_layers_encoders_and_macros()
    {
        var original = H83Backup();
        var json = ViaLayoutFile.Write(original, Def);
        Assert.True(ViaLayoutFile.LooksLikeVia(json));
        Assert.False(KbsFile.LooksLikeKbs(json));
        var root = JsonNode.Parse(json)!;
        Assert.Equal(0xFFFE001BL, (long)root["vendorProductId"]!);
        Assert.Equal("KC_VOLD", (string?)root["encoders"]![0]![0]![0]);
        Assert.Equal("KC_VOLU", (string?)root["encoders"]![0]![0]![1]);

        var back = ViaLayoutFile.Read(json, Def, Cat);
        Assert.Equal(original.Layers, back.Layers);
        Assert.Equal(original.Encoders, back.Encoders);
        Assert.Equal(original.Macros, back.Macros);
        Assert.Null(back.Lighting);
        Assert.Null(back.Problem());
    }

    [Fact]
    public void Via_accepts_unknown_fields_numbers_and_normalises_names()
    {
        var node = JsonNode.Parse(ViaLayoutFile.Write(H83Backup(), Def))!;
        node["unknownThing"] = new JsonObject { ["a"] = 1 };
        node["layers"]![0]![3] = 4; // numeric keycode 4 = KC_A
        node["layers"]![0]![4] = "esc";
        var back = ViaLayoutFile.Read(node.ToJsonString(), Def, Cat);
        Assert.Equal("KC_A", back.Layers[0][3]);
        Assert.Equal("KC_ESC", back.Layers[0][4]);
    }

    [Fact]
    public void Via_refuses_another_keyboard()
    {
        var node = JsonNode.Parse(ViaLayoutFile.Write(H83Backup(), Def))!;
        node["vendorProductId"] = 0x320F50C2L;
        var ex = Assert.Throws<FormatException>(() => ViaLayoutFile.Read(node.ToJsonString(), Def, Cat));
        Assert.Contains("320F:50C2", ex.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"layers":[]}""")]
    [InlineData("""{"vendorProductId":"x","layers":[]}""")]
    [InlineData("""{"vendorProductId":4294836251}""")]
    [InlineData("""{"vendorProductId":4294836251,"layers":[]}""")]
    [InlineData("""{"vendorProductId":4294836251,"layers":[["KC_A"]]}""")]
    [InlineData("""{"vendorProductId":4294836251,"layers":"KC_A"}""")]
    public void Via_refuses_malformed_files(string json) => Assert.Throws<FormatException>(() => ViaLayoutFile.Read(json, Def, Cat));

    [Fact]
    public void Via_refuses_bad_keycodes_macros_and_encoders()
    {
        string With(Action<JsonNode> change)
        {
            var node = JsonNode.Parse(ViaLayoutFile.Write(H83Backup(), Def))!;
            change(node);
            return node.ToJsonString();
        }
        Assert.Throws<FormatException>(() => ViaLayoutFile.Read(With(n => n["layers"]![0]![5] = "KC_NOPE"), Def, Cat));
        Assert.Throws<FormatException>(() => ViaLayoutFile.Read(With(n => n["layers"]![0]![5] = null), Def, Cat));
        Assert.Throws<FormatException>(() => ViaLayoutFile.Read(With(n => n["macros"]![0] = "{KC_A"), Def, Cat));
        Assert.Throws<FormatException>(() => ViaLayoutFile.Read(With(n => n["macros"]![0] = 5), Def, Cat));
        Assert.Throws<FormatException>(() => ViaLayoutFile.Read(With(n => n["encoders"]![0]![0] = new JsonArray("KC_A")), Def, Cat));
    }
}
