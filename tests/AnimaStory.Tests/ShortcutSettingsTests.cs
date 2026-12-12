namespace AnimaStory.Tests;

public sealed class ShortcutSettingsTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("animastory-shortcuts-");
    private string SettingsPath => Path.Combine(directory.FullName, "settings.json");

    [Fact]
    public void ReassignedAndClearedShortcutsSurviveReloadUntilDeviceReset()
    {
        var settings = AppSettings.Load(SettingsPath);
        settings.ScriptZoom = 130;
        settings.WordWrap = false;
        settings.KeyboardLayout = "Russian (ANSI)";

        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, "Ctrl+J"));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Italic, ""));

        var reloaded = AppSettings.Load(SettingsPath);
        Assert.Equal("Ctrl+J", reloaded.Shortcut(AppCommand.Bold));
        Assert.Empty(reloaded.Shortcut(AppCommand.Italic));
        Assert.True(reloaded.ResetShortcuts());

        var reset = AppSettings.Load(SettingsPath);
        Assert.Equal("Ctrl+B", reset.Shortcut(AppCommand.Bold));
        Assert.Equal("Ctrl+I", reset.Shortcut(AppCommand.Italic));
        Assert.Empty(reset.Shortcuts);
        Assert.Equal(130, reset.ScriptZoom);
        Assert.False(reset.WordWrap);
        Assert.Equal("Russian (ANSI)", reset.KeyboardLayout);
    }

    [Fact]
    public void ConflictsKeepBothBindingsAndTheSavedFile()
    {
        var settings = AppSettings.Load(SettingsPath);
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, "Ctrl+J"));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Italic, "Ctrl+B"));
        var saved = File.ReadAllText(SettingsPath);

        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(AppCommand.Italic, "Ctrl+J"));
        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(AppCommand.Bold, null));
        Assert.Equal("Ctrl+J", settings.Shortcut(AppCommand.Bold));
        Assert.Equal("Ctrl+B", settings.Shortcut(AppCommand.Italic));
        Assert.Equal(saved, File.ReadAllText(SettingsPath));

        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Italic, null));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, null));
        var reset = AppSettings.Load(SettingsPath);
        Assert.Equal("Ctrl+B", reset.Shortcut(AppCommand.Bold));
        Assert.Equal("Ctrl+I", reset.Shortcut(AppCommand.Italic));
    }

    [Theory]
    [InlineData(nameof(AppCommand.ZoomIn), "Ctrl+Add")]
    [InlineData(nameof(AppCommand.ZoomOut), "Ctrl+Subtract")]
    public void ShortcutAssignmentAndResetBothCheckKeypadAliases(string commandName, string alias)
    {
        var command = Enum.Parse<AppCommand>(commandName);
        var settings = AppSettings.Load(SettingsPath);
        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(AppCommand.Bold, alias));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(command, "Ctrl+L"));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, alias));

        var saved = File.ReadAllText(SettingsPath);
        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(command, null));
        Assert.Equal("Ctrl+L", settings.Shortcut(command));
        Assert.Null(settings.ShortcutAlias(command));
        Assert.Equal(saved, File.ReadAllText(SettingsPath));

        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, null));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(command, null));
        Assert.Equal(alias, AppSettings.Load(SettingsPath).ShortcutAlias(command));
    }

    [Fact]
    public void FailedSaveRollsBackAssignmentClearAndBothResetPaths()
    {
        var settings = AppSettings.Load(SettingsPath);
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Bold, "Ctrl+J"));
        var backup = SettingsPath + ".backup";
        File.Move(SettingsPath, backup);
        Directory.CreateDirectory(SettingsPath);

        Assert.Equal(ShortcutChange.SaveFailed, settings.ChangeShortcut(AppCommand.Italic, "Ctrl+K"));
        Assert.Equal(ShortcutChange.SaveFailed, settings.ChangeShortcut(AppCommand.Bold, ""));
        Assert.Equal(ShortcutChange.SaveFailed, settings.ChangeShortcut(AppCommand.Bold, null));
        Assert.False(settings.ResetShortcuts());
        Assert.Equal("Ctrl+J", settings.Shortcut(AppCommand.Bold));
        Assert.Equal("Ctrl+I", settings.Shortcut(AppCommand.Italic));
        Assert.Equal("Ctrl+J", AppSettings.Load(backup).Shortcut(AppCommand.Bold));
        Assert.Empty(directory.GetFiles("*.tmp"));
    }

    public void Dispose() => directory.Delete(recursive: true);
}
