using H83Studio.Core.Ajazz;
using H83Studio.Core.Keycodes;
using H83Studio.Core.Macros;

namespace H83Studio.Core.Tests;

/// <summary>Macro library, space used, AK992 gap setting and AK992 mouse events (C15).</summary>
public class MacroLibraryTests
{
    private readonly KeycodeCatalog _c = KeycodeCatalog.Default;

    // ───────────── Library ─────────────

    [Fact]
    public void Library_round_trips_through_json()
    {
        var lib = new MacroLibrary();
        lib.Save("Firma", "Saludos,{KC_ENT}Ana");
        lib.Save("copiar", "{KC_LCTL,KC_C}");
        lib.Save("clic", "{@LEFT}{100}{+@RIGHT}{-@RIGHT}");

        var json = MacroLibrary.Serialize(lib.Entries);
        Assert.Contains("\"format\": \"KBStudio.Macros\"", json);
        Assert.Contains("\"version\": 1", json);

        var back = MacroLibrary.Deserialize(json);
        Assert.Equal(lib.Entries, back);
        Assert.Equal(["clic", "copiar", "Firma"], back.Select(e => e.Name)); // sorted, case ignored
        Assert.True(back[0].UsesMouse);
        Assert.False(back[1].UsesMouse);
    }

    [Fact]
    public void Library_save_replaces_same_name_ignoring_case()
    {
        var lib = new MacroLibrary();
        lib.Save("Hola", "hola");
        lib.Save(" hola ", "adiós");
        Assert.Single(lib.Entries);
        Assert.Equal("adiós", lib.Find("HOLA")!.Text);
        Assert.Throws<FormatException>(() => lib.Save("  ", "x"));
        Assert.Throws<FormatException>(() => lib.Save("roto", "{KC_A"));
        Assert.True(lib.Remove("hola"));
        Assert.Empty(lib.Entries);
    }

    [Fact]
    public void Library_import_skips_duplicates_and_renames_clashes()
    {
        var lib = new MacroLibrary([new("A", "a")]);
        int added = lib.Import([new("A", "a"), new("A", "otra"), new("B", "b")]);
        Assert.Equal(2, added);
        Assert.Equal(["A", "A (2)", "B"], lib.Entries.Select(e => e.Name));
        Assert.Equal("otra", lib.Find("A (2)")!.Text);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":\"Other\",\"version\":1,\"macros\":[]}")]
    [InlineData("{\"format\":\"KBStudio.Macros\",\"version\":2,\"macros\":[]}")]
    [InlineData("{\"format\":\"KBStudio.Macros\",\"version\":1,\"macros\":[{\"name\":\"\",\"text\":\"a\"}]}")]
    [InlineData("{\"format\":\"KBStudio.Macros\",\"version\":1,\"macros\":[{\"name\":\"x\",\"text\":\"{KC_A\"}]}")]
    public void Library_rejects_bad_files(string json) => Assert.Throws<FormatException>(() => MacroLibrary.Deserialize(json));

    // ───────────── Space used ─────────────

    [Fact]
    public void Ak992_size_matches_the_built_blob()
    {
        string[] texts = ["hola", "", "{KC_LCTL,KC_C}{50}{@LEFT}"];
        var compiled = texts.Select(t => (IReadOnlyList<Ak992MacroEvent>)Ak992Macros.Compile(t, _c)).ToList();
        int size = Ak992Macros.BlobSizeFor(texts, _c);
        Assert.Equal(Ak992Macros.Build(compiled).Length, size);
        // header 16 + 6 per macro + 4 per event: hola = 8 events, combo = 4, click = 2
        Assert.Equal(0x10 + 6 * 3 + 4 * (8 + 4 + 2), size);
    }

    [Fact]
    public void Ak992_space_is_the_reported_size_or_3072()
    {
        Assert.Equal(3072, Ak992Macros.MacroSpace(0));
        Assert.Equal(2048, Ak992Macros.MacroSpace(2048));
    }

    [Fact]
    public void Ak992_size_names_the_macro_that_does_not_compile()
    {
        var ex = Assert.Throws<FormatException>(() => Ak992Macros.BlobSizeFor(["ok", "ñ"], _c));
        Assert.StartsWith("Macro M1:", ex.Message);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public void H83_size_is_the_encoded_buffer_and_mouse_is_refused()
    {
        var codec = new MacroCodec(_c);
        Assert.Equal(7, codec.Encode(["ab", "{KC_A}"]).Length); // a b 00, then 01 01 04 00
        var ex = Assert.Throws<FormatException>(() => codec.Encode(["{@LEFT}"]));
        Assert.Contains("AK992", ex.InnerException!.Message);
        Assert.Throws<FormatException>(() => codec.Encode(["{+@LEFT}"]));
    }

    // ───────────── Gap setting ─────────────

    [Fact]
    public void Ak992_gap_setting_is_applied_to_every_event()
    {
        var ev = Ak992Macros.Compile("a{100}b", _c, gapMs: 25);
        Assert.Equal(4, ev.Count);
        Assert.Equal(25, ev[0].DelayMs);
        Assert.Equal(125, ev[1].DelayMs); // the Wait block adds to the gap after "a" up
        Assert.Equal(25, ev[3].DelayMs);
        Assert.All(Ak992Macros.Compile("xyz", _c, gapMs: 255), e => Assert.Equal(255, e.DelayMs));
        Assert.All(Ak992Macros.Compile("xyz", _c), e => Assert.Equal(Ak992Macros.DefaultGapMs, e.DelayMs));
    }

    [Fact]
    public void Ak992_gap_outside_1_to_255_is_rejected_or_clamped()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Ak992Macros.Compile("a", _c, gapMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ak992Macros.Compile("a", _c, gapMs: 256));
        Assert.Equal(1, Ak992Macros.ClampGap(-5));
        Assert.Equal(255, Ak992Macros.ClampGap(1000));
        Assert.Equal(40, Ak992Macros.ClampGap(40));
    }

    // ───────────── Mouse ─────────────

    [Fact]
    public void Mouse_steps_parse_and_print()
    {
        const string text = "{@LEFT}{+@right}{-@RIGHT}{@forward}";
        var steps = MacroSteps.Parse(text);
        Assert.Equal(4, steps.Count);
        Assert.All(steps, s => Assert.Equal(MacroStepKind.Mouse, s.Kind));
        Assert.Equal(MacroMouseAction.Click, steps[0].Mouse);
        Assert.Equal(MacroMouseAction.Down, steps[1].Mouse);
        Assert.Equal(MacroMouseAction.Up, steps[2].Mouse);
        Assert.Equal("RIGHT", steps[1].KeyList[0]);
        Assert.Equal("{@LEFT}{+@RIGHT}{-@RIGHT}{@FORWARD}", MacroSteps.ToText(steps));
        Assert.True(MacroMouse.Uses(text));
        Assert.False(MacroMouse.Uses("{KC_A}"));
    }

    [Fact]
    public void Mouse_steps_encode_as_type_1_with_button_mask()
    {
        // Type 1 | 0x80 on press, Code = button mask (inferred, then verified on the keyboard on 2026-12-08).
        var ev = Ak992Macros.Compile("{@LEFT}{+@MIDDLE}{-@MIDDLE}{@BACK}{@FORWARD}{@RIGHT}", _c);
        Assert.Equal(
        [
            new(10, true, 0x01, 0x01), new(10, false, 0x01, 0x01),
            new(10, true, 0x01, 0x04), new(10, false, 0x01, 0x04),
            new(10, true, 0x01, 0x08), new(10, false, 0x01, 0x08),
            new(10, true, 0x01, 0x10), new(10, false, 0x01, 0x10),
            new(10, true, 0x01, 0x02), new(10, false, 0x01, 0x02),
        ], ev);

        var blob = Ak992Macros.Build([Ak992Macros.Compile("{@LEFT}", _c)]);
        // header (16) + offset (2) + count/reserved (4) + 2 events
        Assert.Equal(Convert.FromHexString("AA551E00010000000000000000000000120002000000" + "0A008101" + "0A000101"), blob);
        Assert.Throws<FormatException>(() => Ak992Macros.Compile("{@WHEEL}", _c));
    }
}
