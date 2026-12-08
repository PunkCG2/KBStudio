using H83Studio.Core.Keycodes;
using H83Studio.Core.Layout;
using H83Studio.Core.Macros;

namespace H83Studio.Core.Tests;

public class KeycodeCatalogTests
{
    private readonly KeycodeCatalog _c = KeycodeCatalog.Default;

    [Theory]
    [InlineData("KC_A", 0x0004)]
    [InlineData("KC_ESC", 0x0029)]
    [InlineData("MO(1)", 0x5221)]
    [InlineData("TG(2)", 0x5262)]
    [InlineData("LT(1,KC_SPC)", 0x412C)]
    [InlineData("LCTL(KC_C)", 0x0106)]
    [InlineData("LCTL(LSFT(KC_A))", 0x0304)]
    [InlineData("RALT(KC_E)", 0x1408)]
    [InlineData("MT(MOD_LCTL|MOD_LSFT,KC_A)", 0x2304)]
    [InlineData("LCTL_T(KC_A)", 0x2104)]
    [InlineData("OSM(MOD_LSFT)", 0x52A2)]
    [InlineData("MACRO(3)", 0x7703)]
    [InlineData("QK_BOOT", 0x7C00)]
    [InlineData("0x7C03", 0x7C03)]
    [InlineData("a", 0x0004)]
    public void Parses(string text, int expected)
    {
        Assert.True(_c.TryParse(text, out var v), text);
        Assert.Equal(expected, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("KC_NOPE")]
    [InlineData("MO(99)")]
    [InlineData("LT(1,MO(2))")]
    [InlineData("LCTL(RSFT(KC_A))")]
    public void RejectsInvalid(string text) => Assert.False(_c.TryParse(text, out _));

    [Theory]
    [InlineData(0x5221)]
    [InlineData(0x412C)]
    [InlineData(0x0106)]
    [InlineData(0x0304)]
    [InlineData(0x1408)]
    [InlineData(0x2304)]
    [InlineData(0x52A2)]
    [InlineData(0x7703)]
    [InlineData(0x7C03)]
    [InlineData(0x7820)]
    [InlineData(0x00A8)]
    public void RoundTrips(int value)
    {
        var code = _c.ToCode((ushort)value);
        Assert.True(_c.TryParse(code, out var back), code);
        Assert.Equal(value, back);
    }

    [Fact]
    public void Labels() => Assert.Equal("Esc", _c.ToLabel(0x29));

    [Fact]
    public void HasPickerCategories() =>
        Assert.Equal(["basic", "media", "macro", "layers", "special", "qmk_lighting", "custom"], _c.Categories.Select(c => c.Id));
}

public class KeyboardDefinitionTests
{
    [Fact]
    public void H83ProDefinition()
    {
        var d = KeyboardDefinition.H83Pro;
        Assert.Equal(0xFFFE, d.VendorId);
        Assert.Equal(0x001B, d.ProductId);
        Assert.Equal(6, d.Rows);
        Assert.Equal(16, d.Cols);
        Assert.Equal(83, d.Keys.Count);
        Assert.Equal(1, d.EncoderCount);
        Assert.Equal(16.25, d.Width);
        Assert.True(d.HasRgbMatrix);
        var knob = Assert.Single(d.Keys, k => k.EncoderIndex == 0);
        Assert.Equal((0, 15), (knob.Row, knob.Col));
        Assert.Equal(83, d.Keys.Select(k => (k.Row, k.Col)).Distinct().Count());
    }
}

public class MacroCodecTests
{
    private readonly MacroCodec _m = new(KeycodeCatalog.Default);

    [Fact]
    public void EncodesTextTapsChordsAndDelay()
    {
        var bytes = _m.Encode(["hi{KC_ENT}", "{KC_LCTL,KC_C}{100}", ""]);
        byte[] expected =
        [
            (byte)'h', (byte)'i', 1, 1, 0x28, 0,
            1, 2, 0xE0, 1, 2, 0x06, 1, 3, 0x06, 1, 3, 0xE0, 1, 4, (byte)'1', (byte)'0', (byte)'0', (byte)'|', 0,
            0,
        ];
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void RoundTrips()
    {
        string[] macros = ["hola {KC_ENT}", "{+KC_LSFT}abc{-KC_LSFT}{50}", @"\{x\}", ""];
        var decoded = _m.Decode(_m.Encode(macros), 4);
        Assert.Equal(macros, decoded);
    }

    [Theory]
    [InlineData("{MO(1)}")]
    [InlineData("{KC_FOO}")]
    [InlineData("abc{")]
    [InlineData("ñ")]
    public void RejectsInvalid(string macro) => Assert.Throws<FormatException>(() => _m.Encode([macro]));
}
