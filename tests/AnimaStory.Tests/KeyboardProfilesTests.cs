namespace AnimaStory.Tests;

public sealed class KeyboardProfilesTests
{
    [Fact]
    public void IncludesEveryUnityProfile()
    {
        Assert.Equal(27, KeyboardProfiles.Names.Count);
        Assert.Equal(27, KeyboardProfiles.Names.Distinct().Count());
        Assert.Equal(KeyboardProfiles.Auto, KeyboardProfiles.Names[0]);
    }

    [Theory]
    [InlineData("00000419", "en-US", "Russian (ANSI)", KeyboardGeometry.Ansi)]
    [InlineData("00010409", "en-US", "US Dvorak (ANSI)", KeyboardGeometry.Ansi)]
    [InlineData("0001040c", "en-US", "French AZERTY, Standard (ISO)", KeyboardGeometry.Iso)]
    [InlineData("00000411", "en-US", "Japanese (JIS)", KeyboardGeometry.Jis)]
    [InlineData("00010416", "pt-BR", "Brazilian ABNT2", KeyboardGeometry.Abnt2)]
    [InlineData(null, "de-CH", "Swiss German QWERTZ (ISO)", KeyboardGeometry.Iso)]
    public void SelectsTheActiveLayoutAndItsGeometry(string? layoutId, string culture, string expected, KeyboardGeometry geometry)
    {
        var profile = KeyboardProfiles.Detect(layoutId, culture);
        Assert.Equal(expected, profile);
        Assert.Equal(geometry, KeyboardProfiles.Geometry(profile));
    }

    [Theory]
    [InlineData("Russian (ISO)", "W", "W", "Ц", "W")]
    [InlineData("German QWERTZ (ISO)", "Y", "Y", "Z", "Z")]
    [InlineData("French AZERTY, Legacy (ISO)", "Q", "Q", "A", "A")]
    [InlineData("French AZERTY, Legacy (ISO)", "D1", "1", "&", "D1")]
    [InlineData("US (ANSI)", "B", "B", null, "B")]
    public void ShowsTheProfileLegendAndFindsTheLogicalShortcut(
        string profile, string position, string primary, string? secondary, string logical)
    {
        Assert.Equal((primary, secondary), KeyboardProfiles.Legends(profile, position, primary));
        Assert.Equal(logical, KeyboardProfiles.LogicalKey(profile, position));
    }
}
