using System.Text.Json;
using Avalonia.Input;

namespace AnimaStory.Tests;

public sealed class PhysicalShortcutTests
{
    [Theory]
    [InlineData(nameof(AppCommand.Bold), PhysicalKey.B, Key.B, Key.N)]
    [InlineData(nameof(AppCommand.Italic), PhysicalKey.I, Key.I, Key.C)]
    public void FormattingMatchesThePositionAcrossLogicalKeyChanges(
        string commandName, PhysicalKey position, Key originalKey, Key changedKey)
    {
        var command = Enum.Parse<AppCommand>(commandName);
        var settings = new AppSettings();

        Assert.True(settings.ShortcutMatches(command, Input(position, originalKey)));
        Assert.True(settings.ShortcutMatches(command, Input(position, changedKey)));
        Assert.False(settings.ShortcutMatches(command, Input(PhysicalKey.X, originalKey)));
    }

    [Theory]
    [InlineData(PhysicalKey.V, Key.OemPeriod, Key.V, "Ctrl+Shift+V")]
    [InlineData(PhysicalKey.Semicolon, Key.M, Key.OemSemicolon, "Ctrl+Shift+OemSemicolon")]
    [InlineData(PhysicalKey.Slash, Key.OemPeriod, Key.OemQuestion, "Ctrl+Shift+OemQuestion")]
    [InlineData(PhysicalKey.NumPad1, Key.End, Key.NumPad1, "Ctrl+Shift+NumPad1")]
    public void RebindingAndReloadingPreserveThePhysicalChord(
        PhysicalKey position, Key captureKey, Key switchedKey, string expected)
    {
        const KeyModifiers modifiers = KeyModifiers.Control | KeyModifiers.Shift;
        var capture = AppSettings.Gesture(Input(position, captureKey, modifiers));
        Assert.Equal(expected, capture);

        var settings = new AppSettings();
        settings.Shortcuts[nameof(AppCommand.Bold)] = capture;
        var reloaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;

        Assert.True(reloaded.ShortcutMatches(AppCommand.Bold, Input(position, switchedKey, modifiers)));
        Assert.False(reloaded.ShortcutMatches(AppCommand.Bold, Input(position, switchedKey)));
        Assert.False(reloaded.ShortcutMatches(AppCommand.Bold, Input(PhysicalKey.X, switchedKey, modifiers)));
        Assert.False(reloaded.ShortcutMatches(AppCommand.Bold, Input(PhysicalKey.B, Key.B)));
    }

    [Fact]
    public void NativeEventsWithoutAScanCodeStillMatchTheirLogicalKey()
    {
        var settings = new AppSettings();
        Assert.True(settings.ShortcutMatches(AppCommand.Bold, Input(PhysicalKey.None, Key.B)));
        settings.Shortcuts[nameof(AppCommand.Bold)] = "";
        Assert.False(settings.ShortcutMatches(AppCommand.Bold, Input(PhysicalKey.None, Key.B)));
    }

    [Fact]
    public void KeypadZoomAliasUsesThePhysicalKeyAndRespectsOverrides()
    {
        var settings = new AppSettings();
        var keypad = Input(PhysicalKey.NumPadAdd, Key.Insert);
        Assert.True(settings.ShortcutMatches(AppCommand.ZoomIn, keypad));

        settings.Shortcuts[nameof(AppCommand.ZoomIn)] = "Ctrl+J";
        Assert.False(settings.ShortcutMatches(AppCommand.ZoomIn, keypad));
        Assert.True(settings.ShortcutMatches(AppCommand.ZoomIn, Input(PhysicalKey.J, Key.H)));
    }

    [Theory]
    [InlineData(PhysicalKey.Enter, Key.Enter, "Enter")]
    [InlineData(PhysicalKey.NumPadEnter, Key.Enter, "NumPadEnter")]
    [InlineData(PhysicalKey.ArrowDown, Key.Down, "Down")]
    [InlineData(PhysicalKey.NumPad2, Key.Down, "NumPad2")]
    public void KeysWithTheSameLogicalCodeCanBeBoundSeparately(PhysicalKey position, Key key, string expected)
    {
        var chord = AppSettings.Gesture(Input(position, key, KeyModifiers.Alt | KeyModifiers.Shift));
        Assert.Equal($"Alt+Shift+{expected}", chord);
        Assert.True(ControlShortcutFilter.Matches(chord, expected, ["Alt", "Shift"]));
    }

    private static KeyEventArgs Input(PhysicalKey position, Key key, KeyModifiers modifiers = KeyModifiers.Control) =>
        new() { Key = key, PhysicalKey = position, KeyModifiers = modifiers };
}
