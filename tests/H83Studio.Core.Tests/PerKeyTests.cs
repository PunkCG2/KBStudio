using H83Studio.Core.Firmware;
using H83Studio.Core.Layout;
using H83Studio.Core.Lighting;

namespace H83Studio.Core.Tests;

public class PerKeyTests
{
    [Fact]
    public void EveryKeyButTheKnobHasItsOwnLed()
    {
        var leds = KeyboardDefinition.H83Pro.Keys.Where(k => k.EncoderIndex is null).Select(k => LedMap.Led(k.Row, k.Col)).ToList();
        Assert.All(leds, l => Assert.NotNull(l));
        Assert.Equal(82, leds.Distinct().Count());
        Assert.Null(LedMap.Led(0, 15)); // knob
        Assert.Equal(Enumerable.Range(82, 10), LedMap.LeftSide.Concat(LedMap.RightSide));
    }

    [Fact]
    public void RunsSplitIntoPacketsOfNine()
    {
        var runs = LedMap.Runs([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 21, 91, 95, -1], 9).ToList();
        Assert.Equal([(0, 9), (9, 2), (20, 2), (91, 1)], runs);
    }

    [Theory]
    [InlineData(0, 0, 200, 200, 200, 200)]   // white
    [InlineData(0, 255, 255, 255, 0, 0)]     // red
    [InlineData(85, 255, 255, 0, 255, 0)]    // green (region 1 starts at 43, 85 = 43*2-1 → still region 1)
    [InlineData(170, 255, 255, 0, 0, 255)]   // blue
    public void HsvToRgbMatchesFirmwareFormula(byte h, byte s, byte v, int r, int g, int b)
    {
        var (rr, gg, bb) = LedMap.ToRgb(new Hsv(h, s, v));
        Assert.InRange(Math.Abs(rr - r), 0, 12); // integer formula, same rounding as the firmware
        Assert.InRange(Math.Abs(gg - g), 0, 12);
        Assert.InRange(Math.Abs(bb - b), 0, 12);
    }

    private static string? Find(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "firmware"))) dir = dir.Parent;
        var p = dir is null ? null : Path.Combine(dir.FullName, "firmware", "builds", name);
        return p is not null && File.Exists(p) ? p : null;
    }

    [Fact]
    public void PatchedFactoryImageOnlyChangesHooksAndAddOn()
    {
        var patched = Find("v83p-factory-perkey.bin");
        var dir = patched is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(patched))!;
        var factory = dir is null ? null : Directory.GetFiles(dir, "v83p-factory-2*.bin").FirstOrDefault();
        if (patched is null || factory is null) return; // only on the developer's machine
        var a = File.ReadAllBytes(factory);
        var b = File.ReadAllBytes(patched);
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i]) continue;
            bool hook1 = i >= 0x5F04 && i < 0x5F0A, hook2 = i >= 0x56B6 && i < 0x56BA, addOn = i >= 0x10000 && i < 0x11000;
            Assert.True(hook1 || hook2 || addOn, $"unexpected change at 0x{0x08000000 + i:X8}");
        }
        var analysis = FirmwareImage.Analyze(b, 36 * 1024);
        Assert.Equal(Compatibility.Compatible, analysis.Verdict);
        Assert.True(FirmwareImage.IsThisKeyboard(analysis));
    }
}

public class FactoryKeycodeTests
{
    [Fact]
    public void FactoryCustomKeysHaveManualNames()
    {
        var c = Keycodes.KeycodeCatalog.Default;
        Assert.True(c.TryParse("CUSTOM(0)", out var bt1));
        Assert.Equal("BT1", c.ToLabel(bt1));
        Assert.True(c.TryParse("CUSTOM(3)", out var g24));
        Assert.Equal("2.4G", c.ToLabel(g24));
        Assert.True(c.TryParse("CUSTOM(5)", out var bat));
        Assert.Contains("batería", c.Explain(bat));
        Assert.True(c.TryParse("QK_CLEAR_EEPROM", out var ee));
        Assert.Contains("3 s", c.Explain(ee));
        var custom = c.Categories.Single(k => k.Id == "custom");
        Assert.Equal(6, custom.Keycodes.Count);
    }
}

public class IndicatorTests
{
    [Fact]
    public void IndicatorsRoundTripAndRejectBadModes()
    {
        var ind = new Lighting.Indicators(
            new(Lighting.IndicatorMode.Custom, new Lighting.Hsv(85, 255, 200)),
            new(Lighting.IndicatorMode.Hidden, new Lighting.Hsv(0, 0, 0)));
        var bytes = ind.ToBytes();
        Assert.Equal([1, 85, 255, 200, 2, 0, 0, 0], bytes);
        Assert.Equal(ind, Lighting.Indicators.FromBytes(bytes));
        Assert.Null(Lighting.Indicators.FromBytes([3, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Null(Lighting.Indicators.FromBytes([0, 0, 0]));
    }
}

public class LayerSchemeTests
{
    [Fact]
    public void LayerSchemeRoundTrip()
    {
        var ls = new Lighting.LayerScheme(Lighting.LayerSchemeMode.PerLayer, 40, [new(1, 2, 3), new(85, 255, 255), new(4, 5, 6), new(191, 255, 255)]);
        var b = ls.ToBytes();
        Assert.Equal(14, b.Length);
        Assert.Equal([1, 40, 1, 2, 3, 85, 255, 255], b[..8]);
        var back = Lighting.LayerScheme.FromBytes(b)!;
        Assert.True(back.Enabled);
        Assert.Equal(ls.Colors, back.Colors);
        Assert.Equal(Lighting.LayerSchemeMode.ByType, Lighting.LayerScheme.FromBytes([2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])!.Mode);
        Assert.Null(Lighting.LayerScheme.FromBytes([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
    }

    [Theory]
    [InlineData(0x00, 0x01, 0, 0, false)]
    [InlineData(0x02, 0x01, 0, 1, false)]
    [InlineData(0x00, 0x04, 2, 2, true)]
    [InlineData(0x08, 0x04, 2, 3, true)]
    public void LayerStateFromLiveValues(byte active, byte def, int baseLayer, int top, bool mac)
    {
        var s = new Lighting.LayerStateInfo(active, def);
        Assert.Equal(baseLayer, s.BaseLayer);
        Assert.Equal(top, s.TopLayer);
        Assert.Equal(mac, s.IsMac);
    }
}

public class ColorMathTests
{
    [Theory]
    [InlineData("#FF0000")]
    [InlineData("#00FF00")]
    [InlineData("#0000FF")]
    [InlineData("#FFFFFF")]
    [InlineData("#FF8800")]
    [InlineData("#7A3CC8")]
    [InlineData("#102030")]
    public void TypedColoursComeBackClose(string hex)
    {
        Assert.True(Lighting.ColorMath.TryParseHex(hex, out var r, out var g, out var b));
        var (fr, fg, fb) = Lighting.LedMap.ToRgb(Lighting.ColorMath.ToHsv(r, g, b));
        Assert.InRange(Math.Abs(fr - r), 0, 6);
        Assert.InRange(Math.Abs(fg - g), 0, 6);
        Assert.InRange(Math.Abs(fb - b), 0, 6);
    }

    [Fact]
    public void HexParsing()
    {
        Assert.True(Lighting.ColorMath.TryParseHex("f80", out var r, out var g, out var b));
        Assert.Equal((0xFF, 0x88, 0x00), (r, g, b));
        Assert.True(Lighting.ColorMath.TryParseHex(" #00aaFF ", out r, out g, out b));
        Assert.Equal((0x00, 0xAA, 0xFF), (r, g, b));
        Assert.False(Lighting.ColorMath.TryParseHex("#12345", out _, out _, out _));
        Assert.False(Lighting.ColorMath.TryParseHex("zzzzzz", out _, out _, out _));
    }
}

public class BackupValidationTests
{
    [Fact]
    public void MalformedBackupsAreRejected()
    {
        var ok = new KeyboardBackup { Layers = [["KC_A"]], Macros = ["hola"] };
        Assert.Null(ok.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [["KC_A"]], Macros = [null!] }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [null!], Macros = [] }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [["KC_A", null!]], Macros = [] }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [], Macros = [] }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [["KC_A"]], Macros = [], PerKeyColors = ["zz0000"] }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [["KC_A"]], Macros = [], PerKeyReaction = "0102" }.Problem());
        Assert.NotNull(new KeyboardBackup { Layers = [["KC_A"]], Macros = [], Encoders = [null!] }.Problem());
    }

    [Fact]
    public void SensitiveListsMacrosAndRiskyKeys()
    {
        var b = new KeyboardBackup { Layers = [["KC_A", "MACRO(0)", "QK_BOOT", "QK_CLEAR_EEPROM"]], Macros = ["{KC_LGUI}r", ""] };
        var lines = b.Sensitive(16);
        Assert.Equal(4, lines.Count);
        Assert.Contains(lines, l => l.Contains("{KC_LGUI}r"));
        Assert.Contains(lines, l => l.Contains("MACRO(0)"));
    }

    [Fact]
    public void TruncatedMacroBufferDoesNotReadPastTheEnd()
    {
        var codec = new Macros.MacroCodec(Keycodes.KeycodeCatalog.Default);
        foreach (var tail in new byte[][] { [0x01, 0x01], [0x01, 0x02], [0x01, 0x03], [0x01, 0x04, (byte)'1'] })
        {
            var macros = codec.Decode([(byte)'a', .. tail], 2);
            Assert.Equal(2, macros.Count);
            Assert.All(macros, m => Assert.NotNull(m)); // no IndexOutOfRangeException; an unterminated macro is dropped
        }
    }
}
