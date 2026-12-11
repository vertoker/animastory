using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal enum AppCommand { Bold, Italic, ZoomIn, ZoomOut, ResetZoom, ToggleReading }

internal sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "settings.json");
    public int ScriptZoom { get; set; } = 100;
    public bool WordWrap { get; set; } = true;
    public string DefaultScriptMode { get; set; } = "Live Preview";
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    private static readonly Dictionary<AppCommand, string> Defaults = new()
    {
        [AppCommand.Bold] = "Ctrl+B", [AppCommand.Italic] = "Ctrl+I",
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
        if (settingsScreen is not null && settingsLanguage != EditorStrings.Language)
        { editorLayers.Children.Remove(settingsScreen); settingsScreen = null; }
        settingsScreen ??= BuildSettings();
        settingsScreen.IsVisible = true;
        UpdatePreviewVisibility();
    }

    private void CloseSettings()
    {
        if (settingsScreen is not null) settingsScreen.IsVisible = false;
        UpdatePreviewVisibility();
    }

    private string settingsCategory = "Interface";
    private string? settingsLanguage;

    private void RebuildSettings()
    {
        if (settingsScreen is not null) editorLayers.Children.Remove(settingsScreen);
        settingsScreen = BuildSettings();
        settingsScreen.IsVisible = true;
    }

    private Control BuildSettings()
    {
        string L(string value) => EditorStrings.Get(value);
        settingsLanguage = EditorStrings.Language;
        var detail = new ContentControl();
        var categories = compact ? new[] { "Interface", "Script" } : new[] { "Interface", "Script", "Controls" };
        if (!categories.Contains(settingsCategory)) settingsCategory = "Interface";
        var navigation = new StackPanel { Orientation = compact ? Orientation.Horizontal : Orientation.Vertical, Spacing = 2 };
        var navButtons = new Dictionary<string, Button>();
        var heading = EditorTheme.Title("", 23);

        Control Row(string label, Control field, string? help = null)
        {
            var title = EditorTheme.Label(L(label), 14);
            title.TextWrapping = TextWrapping.Wrap;
            Control labelControl = title;
            if (help is not null)
            {
                var tip = EditorTheme.Button("?", quiet: true);
                tip.Width = tip.Height = tip.MinWidth = tip.MinHeight = 28;
                tip.Padding = new Thickness(0);
                Avalonia.Automation.AutomationProperties.SetName(tip, L(help));
                ToolTip.SetTip(tip, L(help));
                tip.Flyout = new Flyout { Content = new TextBlock { Text = L(help), MaxWidth = 280, TextWrapping = TextWrapping.Wrap } };
                var labelGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 5, Children = { title, tip } };
                Grid.SetColumn(tip, 1);
                labelControl = labelGrid;
            }
            if (compact)
                return new StackPanel { Spacing = 6, Margin = new Thickness(0, 5), Children = { labelControl, field } };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 18, MinHeight = 48,
                Children = { labelControl, field } };
            Grid.SetColumn(field, 1);
            field.VerticalAlignment = VerticalAlignment.Center;
            return row;
        }
        Control Page(Control content) => new Border
        {
            Background = EditorTheme.Panel, Padding = new Thickness(compact ? 14 : 22),
            Child = EditorTheme.DialogScroll(content)
        };
        var languages = EditorStrings.Languages;
        var language = new ComboBox { ItemsSource = languages.Select(item => item.Name).ToArray(),
            SelectedIndex = Math.Max(0, languages.ToList().FindIndex(item => item.Code == EditorStrings.Language)), HorizontalAlignment = HorizontalAlignment.Stretch };
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0 || language.SelectedIndex >= languages.Count) return;
            var next = languages[language.SelectedIndex].Code;
            if (next == EditorStrings.Language) return;
            EditorStrings.SetLanguage(next);
            RebuildSettings();
        };
        var interfacePage = Page(new StackPanel { Spacing = 8, Children = { Row("Language", language, "Choose the application language.") } });

        string[] modeValues = ["Live Preview", "Source", "Reading"];
        var mode = new ComboBox { ItemsSource = modeValues.Select(L).ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(modeValues, settings.DefaultScriptMode)), HorizontalAlignment = HorizontalAlignment.Stretch };
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            var value = modeValues[mode.SelectedIndex];
            settings.DefaultScriptMode = value; settings.Save(); SetScriptMode(value);
        };
        var zoom = new NumericUpDown { Minimum = 60, Maximum = 180, Increment = 10, Value = settings.ScriptZoom,
            FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(zoom, L("Default text size"));
        Avalonia.Automation.AutomationProperties.SetName(mode, L("Default script view"));
        zoom.ValueChanged += (_, e) => { if (e.NewValue is decimal value) { settings.ScriptZoom = (int)value; settings.Save(); if (scriptZoom is not null) scriptZoom.Value = value; } };
        var wrap = new CheckBox { IsChecked = settings.WordWrap };
        Avalonia.Automation.AutomationProperties.SetName(wrap, L("Wrap long lines"));
        wrap.IsCheckedChanged += (_, _) => { settings.WordWrap = wrap.IsChecked == true; script.WordWrap = settings.WordWrap; settings.Save(); };
        var resetScript = EditorTheme.Button(L("Restore script defaults"));
        resetScript.HorizontalAlignment = HorizontalAlignment.Left;
        resetScript.Click += (_, _) => { mode.SelectedIndex = 0; zoom.Value = 100; wrap.IsChecked = true; };
        var scriptPage = Page(new StackPanel { Spacing = 8, Children =
        {
            Row("Default view", mode, "Choose how the script opens by default."), Row("Default text size (%)", zoom, "Set the default script text size."), Row("Wrap long lines", wrap, "Wrap long script lines to fit the editor."),
            new Separator { Margin = new Thickness(0, 8) }, resetScript
        } });

        Control? controlsPage = compact ? null : Page(BuildControlsPage());
        void SelectCategory(string category)
        {
            settingsCategory = category;
            heading.Text = L(category);
            detail.Content = category switch { "Script" => scriptPage, "Controls" => controlsPage, _ => interfacePage };
            foreach (var (key, button) in navButtons)
            {
                button.Background = key == category ? EditorTheme.AccentSurface : Brushes.Transparent;
                button.Foreground = key == category ? EditorTheme.Accent : EditorTheme.Text;
            }
        }
        foreach (var category in categories)
        {
            var button = EditorTheme.Button(L(category));
            button.CornerRadius = new CornerRadius(0);
            button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            button.MinWidth = compact ? 95 : 0;
            button.Click += (_, _) => SelectCategory(category);
            navButtons.Add(category, button); navigation.Children.Add(button);
        }
        SelectCategory(settingsCategory);
        var close = WorkspaceToolbar.DockButton(L("Close settings"), EditorIcons.Create(EditorIcon.Close));
        close.Click += (_, _) => CloseSettings();
        Control content;
        if (compact)
        {
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { EditorTheme.Title(L("Settings"), 24), close } };
            Grid.SetColumn(close, 1);
            var navScroll = new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 10, Margin = new Thickness(15, 16), Children = { header, navScroll, heading, detail } };
            Grid.SetRow(navScroll, 1); Grid.SetRow(heading, 2); Grid.SetRow(detail, 3); content = grid;
        }
        else
        {
            var sidebar = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 16, 0), Children = { close, EditorTheme.Title(L("Settings"), 30), navigation } };
            close.HorizontalAlignment = HorizontalAlignment.Left;
            var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10, Children = { heading, detail } };
            Grid.SetRow(detail, 1);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), Margin = new Thickness(24, 16), Children = { sidebar, page } };
            Grid.SetColumn(page, 1); content = grid;
        }
        var screen = new Border { Background = EditorTheme.Canvas, Child = content, IsVisible = false };
        editorLayers.Children.Add(screen);
        return screen;
    }
}
