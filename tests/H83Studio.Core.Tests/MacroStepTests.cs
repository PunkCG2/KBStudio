using H83Studio.Core.Hid;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Macros;

namespace H83Studio.Core.Tests;

public class MacroStepTests
{
    private readonly KeycodeCatalog _c = KeycodeCatalog.Default;

    [Fact]
    public void ParsesAllBlockKinds()
    {
        var steps = MacroSteps.Parse("hola {KC_ENT}{KC_LCTL,KC_C}{+KC_LSFT}{-KC_LSFT}{250}\\{x\\}");
        Assert.Equal(
        [
            MacroStep.TextStep("hola "), MacroStep.TapStep("KC_ENT"), MacroStep.ComboStep("KC_LCTL", "KC_C"),
            MacroStep.DownStep("KC_LSFT"), MacroStep.UpStep("KC_LSFT"), MacroStep.DelayStep(250), MacroStep.TextStep("{x}"),
        ], steps, new StepComparer());
    }

    [Fact]
    public void TextRoundTripsThroughSteps()
    {
        const string text = "hola {KC_ENT}{KC_LCTL,KC_C}{+KC_LSFT}a{-KC_LSFT}{250}\\{x\\}\\\\";
        Assert.Equal(text, MacroSteps.ToText(MacroSteps.Parse(text)));
    }

    [Fact]
    public void DecodedComboBecomesOneBlock()
    {
        var codec = new MacroCodec(_c);
        var bytes = codec.Encode(["{KC_LCTL,KC_LSFT,KC_ESC}"]);
        var text = codec.Decode(bytes, 1)[0]; // reads back as presses + reverse releases
        var steps = MacroSteps.Parse(text);
        Assert.Single(steps);
        Assert.Equal(MacroStepKind.Combo, steps[0].Kind);
        Assert.Equal(["KC_LCTL", "KC_LSFT", "KC_ESC"], steps[0].KeyList);
    }

    [Fact]
    public void UnbalancedPressesStayAsDownUp()
    {
        var steps = MacroSteps.Parse("{+KC_LSFT}{+KC_A}{-KC_LSFT}{-KC_A}");
        Assert.Equal(4, steps.Count);
        Assert.All(steps, s => Assert.Contains(s.Kind, new[] { MacroStepKind.Down, MacroStepKind.Up }));
    }

    private static KeyEvent D(byte k, long t = 0) => new(true, k, t);
    private static KeyEvent U(byte k, long t = 0) => new(false, k, t);

    [Fact]
    public void RecorderMakesTextAndCombos()
    {
        var r = new MacroRecorder(_c);
        var steps = r.ToSteps(
        [
            D(0x0B), U(0x0B),                   // h
            D(0xE1), D(0x12), U(0x12), U(0xE1), // Shift+o -> O
            D(0x2C), U(0x2C),                   // space
            D(0xE0), D(0x06), U(0x06), U(0xE0), // Ctrl+C
            D(0x28), U(0x28),                   // Enter
            D(0xE3), U(0xE3),                   // Win alone
        ], includeDelays: false);
        Assert.Equal(
        [
            MacroStep.TextStep("hO "), MacroStep.ComboStep("KC_LCTL", "KC_C"), MacroStep.TapStep("KC_ENT"), MacroStep.TapStep("KC_LGUI"),
        ], steps, new StepComparer());
    }

    [Fact]
    public void RecorderKeepsHoldsAndAddsDelays()
    {
        var r = new MacroRecorder(_c);
        var steps = r.ToSteps(
        [
            D(0x04, 0), D(0x04, 30), D(0x05, 40), U(0x05, 50), U(0x04, 400), // hold a (auto-repeat), tap b
            D(0x06, 1000), U(0x06, 1010),
        ], includeDelays: true);
        Assert.Equal(
        [
            MacroStep.DownStep("KC_A"), MacroStep.TextStep("b"), MacroStep.DelayStep(360), MacroStep.UpStep("KC_A"),
            MacroStep.DelayStep(600), MacroStep.TextStep("c"),
        ], steps, new StepComparer());
    }

    [Fact]
    public void RecorderReleasesKeysLeftHeld()
    {
        var steps = new MacroRecorder(_c).ToSteps([D(0x04), D(0x05)], includeDelays: false);
        Assert.Equal(MacroStepKind.Up, steps[^1].Kind);
        Assert.Equal(2, steps.Count(s => s.Kind == MacroStepKind.Up));
    }

    [Theory]
    [InlineData(0x1E, false, 0x04)] // A
    [InlineData(0x1C, false, 0x28)] // Enter
    [InlineData(0x1C, true, 0x58)]  // keypad Enter
    [InlineData(0x1D, true, 0xE4)]  // right Ctrl
    [InlineData(0x48, true, 0x52)]  // Up arrow
    [InlineData(0x56, false, 0x64)] // ISO key next to left Shift
    public void ScanCodesMapToHid(int scan, bool ext, int hid) => Assert.Equal((byte)hid, ScanCodes.ToHid(scan, ext));

    private sealed class StepComparer : IEqualityComparer<MacroStep>
    {
        public bool Equals(MacroStep? a, MacroStep? b) =>
            a is not null && b is not null && a.Kind == b.Kind && a.Text == b.Text && a.DelayMs == b.DelayMs && a.KeyList.SequenceEqual(b.KeyList);
        public int GetHashCode(MacroStep s) => s.Kind.GetHashCode();
    }
}
