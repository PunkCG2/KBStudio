using H83Studio.Core.Keycodes;
using Xunit;

namespace H83Studio.Core.Tests;

public class PickerSearchTests
{
    [Fact]
    public void Normalize_drops_case_accents_and_line_breaks()
    {
        Assert.Equal("bateria y anadir", PickerSearch.Normalize("Batería Y\nAÑADIR"));
        Assert.Equal("", PickerSearch.Normalize(null));
    }

    [Theory]
    [InlineData("vol", true)]
    [InlineData("VOLÚMEN", true)] // accents and case are ignored
    [InlineData("subir vol", true)]
    [InlineData("kc_volu", true)]
    [InlineData("bajar", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public void Every_word_must_appear(string query, bool expected)
    {
        var indexed = PickerSearch.Index("KC_VOLU", "Subir volumen", "Volume up", null);
        Assert.Equal(expected, PickerSearch.Matches(indexed, PickerSearch.Terms(query)));
    }

    [Fact]
    public void Catalog_index_finds_spanish_and_english_texts()
    {
        var index = PickerSearch.KeycodeIndex();
        var battery = index.Single(p => p.Key.Category == "custom" && PickerSearch.Matches(p.Value, PickerSearch.Terms("bateria"))).Key;
        Assert.True(PickerSearch.Matches(index[battery], PickerSearch.Terms("Battery")));
        // Layer explanations exist in both languages; the code name matches too.
        var mo1 = index[("layers", "MO(1)")];
        Assert.True(PickerSearch.Matches(mo1, PickerSearch.Terms("mantienes capa")));
        Assert.True(PickerSearch.Matches(mo1, PickerSearch.Terms("hold layer")));
        Assert.True(PickerSearch.Matches(mo1, PickerSearch.Terms("mo(1)")));
    }

    [Fact]
    public void Language_override_is_per_call_and_restored()
    {
        bool before = L.English;
        Assert.Equal("en", L.In(true, () => L.T("es", "en")));
        Assert.Equal("es", L.In(false, () => L.T("es", "en")));
        Assert.Equal(before, L.English);
        Assert.Equal(("Capas", "Layers"), L.Both(() => L.T("Capas", "Layers")));
    }

    [Fact]
    public void Catalog_for_each_language_has_the_same_entries()
    {
        var es = KeycodeCatalog.For(false);
        var en = KeycodeCatalog.For(true);
        Assert.Equal(es.Categories.Select(c => c.Id), en.Categories.Select(c => c.Id));
        Assert.Equal("Capas", es.Categories.Single(c => c.Id == "layers").Label);
        Assert.Equal("Layers", en.Categories.Single(c => c.Id == "layers").Label);
        Assert.Same(es, KeycodeCatalog.For(false));
    }
}
