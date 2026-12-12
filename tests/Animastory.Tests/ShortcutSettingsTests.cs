namespace Animastory.Tests;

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

    [Fact]
    public void UndoRedoAndMouseBindingsSurviveReloadWithoutDefaultConflicts()
    {
        var settings = AppSettings.Load(SettingsPath);
        Assert.True(settings.ShortcutMatches(AppCommand.Undo, "Ctrl+Z"));
        Assert.True(settings.ShortcutMatches(AppCommand.Redo, "Ctrl+Shift+Z"));
        Assert.True(settings.ShortcutMatches(AppCommand.Redo, "Ctrl+Y"));
        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(AppCommand.Highlight, "Ctrl+Shift+Z"));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Redo, "MouseBack"));
        Assert.Equal(ShortcutChange.Saved, settings.ChangeShortcut(AppCommand.Highlight, "Ctrl+Shift+Z"));
        Assert.Equal(ShortcutChange.Conflict, settings.ChangeShortcut(AppCommand.Redo, null));
        var reloaded = AppSettings.Load(SettingsPath);
        Assert.True(reloaded.ShortcutMatches(AppCommand.Redo, "MouseBack"));
        Assert.False(reloaded.ShortcutMatches(AppCommand.Redo, "Ctrl+Y"));
        Assert.True(reloaded.ShortcutMatches(AppCommand.Highlight, "Ctrl+Shift+Z"));
    }

    [Fact]
    public void OlderOverridesTakePrecedenceOverNewDefaults()
    {
        File.WriteAllText(SettingsPath, """{"Shortcuts":{"Bold":"Ctrl+Z","Italic":"Ctrl+Y"}}""");
        var settings = AppSettings.Load(SettingsPath);
        Assert.Empty(settings.Shortcut(AppCommand.Undo));
        Assert.Null(settings.ShortcutAlias(AppCommand.Redo));
        Assert.True(settings.ShortcutMatches(AppCommand.Bold, "Ctrl+Z"));
        Assert.True(settings.ShortcutMatches(AppCommand.Italic, "Ctrl+Y"));
        Assert.True(settings.ResetShortcuts());
        Assert.True(settings.ShortcutMatches(AppCommand.Undo, "Ctrl+Z"));
        Assert.True(settings.ShortcutMatches(AppCommand.Redo, "Ctrl+Y"));
    }

    public void Dispose() => directory.Delete(recursive: true);
}
