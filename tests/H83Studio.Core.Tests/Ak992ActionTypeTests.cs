using H83Studio.Core.Ajazz;
using H83Studio.Core.Keycodes;
using Xunit;

namespace H83Studio.Core.Tests;

/// <summary>Mouse (0x10) and system (0x40) slots, encoded as docs/ak992-protocolo.md §3.2 says.</summary>
public class Ak992ActionTypeTests
{
    private static readonly KeycodeCatalog Cat = KeycodeCatalog.Default;

    [Theory]
    [InlineData(0x01, "Clic izquierdo")]
    [InlineData(0x02, "Clic derecho")]
    [InlineData(0x04, "Clic central")]
    [InlineData(0x08, "Ratón: atrás")]
    [InlineData(0x10, "Ratón: adelante")]
    public void Mouse_buttons_encode_as_type_0x10(byte button, string label)
    {
        var a = Ak992Action.Mouse(button);
        var km = Ak992Keymap.FromBytes(new byte[6]).With(1, a);
        Assert.Equal(new byte[] { 0, 0, 0, 0x10, button, 0x00 }, km.ToBytes());
        var back = Ak992Keymap.FromBytes(km.ToBytes())[1];
        Assert.Equal(a, back);
        Assert.Equal(label, back.Label(Cat));
        Assert.False(back.IsKey);
        Assert.Equal(0, back.Usage);
    }

    [Theory]
    [InlineData(0x01, "Apagar")]
    [InlineData(0x02, "Suspender")]
    [InlineData(0x04, "Despertar")]
    public void System_controls_encode_as_type_0x40(byte code, string label)
    {
        var a = Ak992Action.SystemControl(code);
        Assert.Equal($"40 {code:X2} 00", a.ToString());
        var back = Ak992Keymap.FromHex(Ak992Keymap.FromBytes(new byte[3]).With(0, a).ToHex())[0];
        Assert.Equal(a, back);
        Assert.Equal(label, back.Label(Cat));
    }

    [Fact]
    public void Unknown_mouse_and_system_codes_show_their_byte()
    {
        Assert.Equal("Ratón 0x20", new Ak992Action(0x10, 0x20, 0).Label(Cat));
        Assert.Equal("Sistema 0x08", new Ak992Action(0x40, 0x08, 0).Label(Cat));
    }

    [Fact]
    public void System_controls_are_described_as_untested_and_mouse_buttons_are_not()
    {
        Assert.DoesNotContain("sin probar", Ak992Action.Mouse(0x01).Describe(Cat));
        Assert.Contains("sin probar", Ak992Action.SystemControl(0x02).Describe(Cat));
    }

    [Fact]
    public void Labels_follow_the_language()
    {
        var (es, en) = L.Both(() => Ak992Action.Mouse(0x08).Label(Cat));
        Assert.Equal("Ratón: atrás", es);
        Assert.Equal("Mouse: back", en);
        Assert.Equal("Wake up", L.In(true, () => Ak992Action.SystemControl(0x04).Label(Cat)));
    }

    [Fact]
    public void Every_documented_consumer_usage_has_a_name()
    {
        // The order of the official app's "multimedia" combo (§3.2).
        ushort[] documented = [0x0183, 0x00CD, 0x00B7, 0x00B6, 0x00B5, 0x00EA, 0x00E9, 0x00E2, 0x0223, 0x0227, 0x0226, 0x0224, 0x0225, 0x022A, 0x0221, 0x0194, 0x0192, 0x018A];
        var named = Ak992Action.ConsumerNames.Select(c => c.Usage).ToHashSet();
        Assert.All(documented, u => Assert.Contains(u, named));
        Assert.Equal(documented.Length, named.Count);
        Assert.Equal("Calculadora", Ak992Action.Consumer(0x0192).Label(Cat));
        Assert.Equal(new Ak992Action(0x30, 0x2A, 0x02), Ak992Action.Consumer(0x022A));
    }
}
