using AnimaStory;

namespace AnimaStory.Tests;

public sealed class ControlShortcutFilterTests
{
    [Fact]
    public void FiltersActualKeysAndCombinedModifiers()
    {
        Assert.True(ControlShortcutFilter.Matches("Ctrl+Shift+B", "B", ["Ctrl", "Shift"]));
        Assert.False(ControlShortcutFilter.Matches("Ctrl+B", "B", ["Ctrl", "Shift"]));
        Assert.False(ControlShortcutFilter.Matches("Ctrl+Shift+B", "I", ["Ctrl"]));
        Assert.True(ControlShortcutFilter.Matches("Ctrl+OemPlus", "OemPlus", ["Ctrl"]));
        Assert.True(ControlShortcutFilter.Matches("", null, []));
        Assert.False(ControlShortcutFilter.Matches("", "B", []));
    }
}
