using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal enum AppCommand { Bold, Italic, InsertLink, ZoomIn, ZoomOut, ResetZoom, ToggleReading }

internal sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "settings.json");
    public int ScriptZoom { get; set; } = 100;
    public bool WordWrap { get; set; } = true;
    public string DefaultScriptMode { get; set; } = "Live Preview";
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    private static readonly Dictionary<AppCommand, string> Defaults = new()
    {
        [AppCommand.Bold] = "Ctrl+B", [AppCommand.Italic] = "Ctrl+I", [AppCommand.InsertLink] = "Ctrl+K",
        [AppCommand.ZoomIn] = "Ctrl+OemPlus", [AppCommand.ZoomOut] = "Ctrl+OemMinus",
        [AppCommand.ResetZoom] = "Ctrl+D0", [AppCommand.ToggleReading] = "Ctrl+E"
    };
    public static AppSettings Load()
    {
        try
        {
            var value = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
            if (value is not null)
            {
                value.ScriptZoom = Math.Clamp(value.ScriptZoom, 60, 180);
                value.Shortcuts ??= [];
                if (value.DefaultScriptMode is not ("Live Preview" or "Source" or "Reading")) value.DefaultScriptMode = "Live Preview";
                return value;
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        return new AppSettings();
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    public string Shortcut(AppCommand command) => Shortcuts.GetValueOrDefault(command.ToString(), Defaults[command]);
    public static string DefaultShortcut(AppCommand command) => Defaults[command];
    public bool ShortcutMatches(AppCommand command, KeyEventArgs args)
    {
        var actual = Gesture(args);
        if (Shortcut(command) == actual) return true;
        // Both keypad and main keyboard zoom keys share the default binding.
        return !Shortcuts.ContainsKey(command.ToString()) &&
            ((command == AppCommand.ZoomIn && actual == "Ctrl+Add") || (command == AppCommand.ZoomOut && actual == "Ctrl+Subtract"));
    }
    public static string Gesture(KeyEventArgs args)
    {
        var mods = args.KeyModifiers;
        return (mods.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") +
            (mods.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") +
            (mods.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") +
            (mods.HasFlag(KeyModifiers.Meta) ? "Meta+" : "") + args.Key;
    }
}

public sealed partial class EditorView
{
    private readonly AppSettings settings = AppSettings.Load();
    private Control? settingsScreen;

    private void ApplyScriptDefaults()
    {
        if (scriptZoom is not null) scriptZoom.Value = settings.ScriptZoom;
        script.WordWrap = settings.WordWrap;
        SetScriptMode(settings.DefaultScriptMode);
    }

    internal void ShowSettings()
    {
        settingsScreen ??= BuildSettings();
        settingsScreen.IsVisible = true;
        UpdatePreviewVisibility();
    }

    private void CloseSettings()
    {
        if (settingsScreen is not null) settingsScreen.IsVisible = false;
        UpdatePreviewVisibility();
    }

    private Control BuildSettings()
    {
        var close = WorkspaceToolbar.DockButton("Close settings", EditorIcons.Create(EditorIcon.Close));
        close.Click += (_, _) => CloseSettings();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { EditorTheme.Title("Settings", 27), close } };
        Grid.SetColumn(close, 1);
        var mode = new ComboBox { ItemsSource = new[] { "Live Preview", "Source", "Reading" }, SelectedItem = settings.DefaultScriptMode, HorizontalAlignment = HorizontalAlignment.Stretch };
        mode.SelectionChanged += (_, _) => { if (mode.SelectedItem is string value) { settings.DefaultScriptMode = value; settings.Save(); SetScriptMode(value); } };
        var zoom = new NumericUpDown { Minimum = 60, Maximum = 180, Increment = 10, Value = settings.ScriptZoom,
            FormatString = "0", Width = 136, HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(zoom, "Default text size");
        Avalonia.Automation.AutomationProperties.SetName(mode, "Default script view");
        zoom.ValueChanged += (_, e) => { if (e.NewValue is decimal value) { settings.ScriptZoom = (int)value; settings.Save(); if (scriptZoom is not null) scriptZoom.Value = value; } };
        var wrap = new CheckBox { Content = "Wrap long lines", IsChecked = settings.WordWrap };
        wrap.IsCheckedChanged += (_, _) => { settings.WordWrap = wrap.IsChecked == true; script.WordWrap = settings.WordWrap; settings.Save(); };
        var resetScript = EditorTheme.Button("Restore script defaults");
        resetScript.HorizontalAlignment = HorizontalAlignment.Left;
        resetScript.Click += (_, _) => { mode.SelectedItem = "Live Preview"; zoom.Value = 100; wrap.IsChecked = true; };
        var scriptOptions = new StackPanel
        {
            Spacing = 13,
            Children =
            {
                new StackPanel { Spacing = 5, Children = { EditorTheme.Label("Default view"), mode } },
                new StackPanel { Spacing = 5, Children = { EditorTheme.Label("Default text size (%)"), zoom } },
                wrap,
                new Separator { Margin = new Thickness(0, 3) },
                resetScript
            }
        };
        var format = EditorTheme.Card(scriptOptions, new Thickness(compact ? 14 : 18));
        format.Width = compact ? double.NaN : 420;
        format.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        format.Margin = new Thickness(0, 7, 0, 10);
        var tabs = new List<(string, Control)> { ("Script", format) };
        if (!compact)
        {
            var search = new TextBox { PlaceholderText = "Search shortcuts" };
            var rows = new StackPanel { Spacing = 7 };
            var notice = EditorTheme.Label("Select a shortcut and press a key combination. Escape cancels; Backspace clears.");
            notice.TextWrapping = TextWrapping.Wrap;
            void RefreshRows()
            {
                rows.Children.Clear();
                foreach (var command in Enum.GetValues<AppCommand>())
                {
                    var name = command switch { AppCommand.InsertLink => "Insert link", AppCommand.ZoomIn => "Increase script size", AppCommand.ZoomOut => "Decrease script size", AppCommand.ResetZoom => "Reset script size", AppCommand.ToggleReading => "Toggle reading view", _ => command.ToString() };
                    if (!name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                    string Display() => string.IsNullOrEmpty(settings.Shortcut(command)) ? "Unassigned" : settings.Shortcut(command);
                    var binding = EditorTheme.Button(Display());
                    binding.MinWidth = 120;
                    binding.Click += (_, _) => { binding.Content = "Press keys…"; binding.Focus(); };
                    binding.KeyDown += (_, e) =>
                    {
                        if (!Equals(binding.Content, "Press keys…")) return;
                        e.Handled = true;
                        if (e.Key == Key.Escape) { binding.Content = Display(); return; }
                        if (e.Key == Key.Back) { settings.Shortcuts[command.ToString()] = ""; settings.Save(); binding.Content = Display(); notice.Text = "Shortcut cleared."; return; }
                        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
                        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0) { notice.Text = "Use Ctrl, Alt, or the system key with another key."; return; }
                        var gesture = AppSettings.Gesture(e);
                        if (Enum.GetValues<AppCommand>().Any(other => other != command && settings.Shortcut(other) == gesture)) { notice.Text = "That shortcut is already assigned."; return; }
                        settings.Shortcuts[command.ToString()] = gesture;
                        settings.Save(); binding.Content = gesture; notice.Text = "Shortcut saved.";
                    };
                    binding.LostFocus += (_, _) => binding.Content = Display();
                    var resetOne = EditorTheme.Button("Reset");
                    resetOne.Click += (_, _) =>
                    {
                        var defaultGesture = AppSettings.DefaultShortcut(command);
                        if (Enum.GetValues<AppCommand>().Any(other => other != command && settings.Shortcut(other) == defaultGesture)) { notice.Text = "The default shortcut is already assigned."; return; }
                        settings.Shortcuts.Remove(command.ToString()); settings.Save(); binding.Content = Display(); notice.Text = "Shortcut restored.";
                    };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10, Children = { EditorTheme.Title(name, 13), binding, resetOne } };
                    Grid.SetColumn(binding, 1); Grid.SetColumn(resetOne, 2); rows.Children.Add(row);
                }
            }
            search.TextChanged += (_, _) => RefreshRows();
            var reset = EditorTheme.Button("Restore default shortcuts");
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Click += (_, _) => { settings.Shortcuts.Clear(); settings.Save(); RefreshRows(); notice.Text = "Default shortcuts restored."; };
            RefreshRows();
            tabs.Add(("Shortcuts", EditorTheme.Card(new StackPanel { Spacing = 12,
                Children = { search, notice, rows, reset } }, new Thickness(18))));
        }
        var content = new StackPanel { Spacing = 18, Margin = compact ? new Thickness(15, 20) : new Thickness(28, 30), MaxWidth = 760,
            Children = { header, EditorTheme.DialogTabs(tabs.ToArray()) } };
        var screen = new Border { Background = EditorTheme.Canvas, Child = EditorTheme.DialogScroll(content), IsVisible = false };
        editorLayers.Children.Add(screen);
        return screen;
    }
}
