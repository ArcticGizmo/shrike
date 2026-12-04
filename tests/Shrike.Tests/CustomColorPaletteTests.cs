using Shrike.Core.Settings;

namespace Shrike.Tests;

public class CustomColorPaletteTests
{
    [Theory]
    [InlineData("#ff8800", "#FF8800")]
    [InlineData("ff8800", "#FF8800")]
    [InlineData("#f80", "#FF8800")]
    [InlineData("#80FF8800", "#FF8800")]
    [InlineData(" #ABCDEF ", "#ABCDEF")]
    public void Normalise_accepts_common_hex_forms(string input, string expected)
    {
        Assert.Equal(expected, CustomColorPalette.Normalise(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("red")]
    public void Normalise_rejects_non_colours(string input)
    {
        Assert.Null(CustomColorPalette.Normalise(input));
    }

    [Fact]
    public void Add_puts_newest_first_and_moves_duplicates()
    {
        var stored = CustomColorPalette.Add("", "#111111");
        stored = CustomColorPalette.Add(stored, "#222222");
        stored = CustomColorPalette.Add(stored, "#111111");

        Assert.Equal(["#111111", "#222222"], CustomColorPalette.Parse(stored));
    }

    [Fact]
    public void Add_caps_the_palette_dropping_the_oldest()
    {
        var stored = "";
        for (var i = 0; i < CustomColorPalette.MaxColors + 3; i++)
            stored = CustomColorPalette.Add(stored, $"#0000{i:X2}");

        var colours = CustomColorPalette.Parse(stored);
        Assert.Equal(CustomColorPalette.MaxColors, colours.Count);
        Assert.Equal($"#0000{CustomColorPalette.MaxColors + 2:X2}", colours[0]);
        Assert.DoesNotContain("#000000", colours);
    }

    [Fact]
    public void Add_ignores_invalid_colours()
    {
        Assert.Equal("#111111", CustomColorPalette.Add("#111111", "nope"));
    }

    [Fact]
    public void Remove_drops_only_the_named_colour()
    {
        Assert.Equal(["#222222"], CustomColorPalette.Parse(CustomColorPalette.Remove("#111111,#222222", "#111111")));
    }

    [Fact]
    public void Parse_skips_junk_in_a_hand_edited_file()
    {
        Assert.Equal(["#111111", "#222222"], CustomColorPalette.Parse("#111111, junk ,,#222222,#111111"));
    }
}
