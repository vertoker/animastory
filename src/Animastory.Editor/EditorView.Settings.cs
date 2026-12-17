using System.ComponentModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

internal enum ShortcutChange { Saved, Conflict, SaveFailed }

internal sealed class AppSettings
{
    private static readonly string DefaultFilePath = Path.Combine(AppData.Root, "settings.json");
    private string filePath = DefaultFilePath;
    public string AutosaveMode { get; set; } = "Timed";
    public int AutosaveMinutes { get; set; } = 1;
    public bool BackupsEnabled { get; set; } = true;
    public int BackupLimit { get; set; } = 5;
    public int ScriptZoom { get; set; } = 100;
    public bool WordWrap { get; set; } = true;
    public bool FollowTimeline { get; set; } = true;
    public bool SnapEnabled { get; set; } = true;
    public bool ConfirmTrackRemoval { get; set; } = true;
    public bool SpeechCursor { get; set; } = true;
    public string DefaultScriptMode { get; set; } = "Live Preview";
    public string KeyboardLayout { get; set; } = KeyboardProfiles.Auto;
    public ProjectSort ProjectSort { get; set; }
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultFilePath;
        try
        {
            var value = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            if (value is not null)
            {
                value.filePath = path;
                if (value.AutosaveMode is not ("Timed" or "Manual" or "After each action")) value.AutosaveMode = "Timed";
                value.AutosaveMinutes = Math.Clamp(value.AutosaveMinutes, 1, 1440);
                value.BackupLimit = Math.Clamp(value.BackupLimit, 0, 1000);
                value.ScriptZoom = Math.Clamp(value.ScriptZoom, 60, 180);
                value.Shortcuts ??= [];
                if (!KeyboardProfiles.Names.Contains(value.KeyboardLayout)) value.KeyboardLayout = KeyboardProfiles.Auto;
                if (!Enum.IsDefined(value.ProjectSort)) value.ProjectSort = ProjectSort.Recent;
                if (value.DefaultScriptMode is not ("Live Preview" or "Source" or "Reading")) value.DefaultScriptMode = "Live Preview";
                return value;
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        return new AppSettings { filePath = path };
    }
    public bool Save()
    {
        var temporary = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, filePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    // A null override restores the defaults. An empty override leaves the command unassigned.
    public ShortcutChange ChangeShortcut(AppCommand command, string? value)
    {
        bool IsTaken(string gesture) => gesture.Length > 0 && EditorShortcuts.Definitions.Keys.Any(other => other != command &&
            (Shortcut(other) == gesture || ShortcutAlias(other) == gesture));
        if (IsTaken(value ?? EditorShortcuts.Definitions[command].Default) ||
            value is null && DefaultShortcutAlias(command) is { } alias && IsTaken(alias))
            return ShortcutChange.Conflict;

        var key = command.ToString();
        var hadOverride = Shortcuts.TryGetValue(key, out var previous);
        if (value is null) Shortcuts.Remove(key);
        else Shortcuts[key] = value;
        if (Save()) return ShortcutChange.Saved;

        if (hadOverride) Shortcuts[key] = previous!;
        else Shortcuts.Remove(key);
        return ShortcutChange.SaveFailed;
    }

    public bool ResetShortcuts()
    {
        var previous = Shortcuts;
        Shortcuts = [];
        if (Save()) return true;
        Shortcuts = previous;
        return false;
    }

    public string Shortcut(AppCommand command) => Shortcuts.TryGetValue(command.ToString(), out var custom)
        ? custom : AvailableDefault(command, EditorShortcuts.Definitions[command].Default) ?? "";

    public string? ShortcutAlias(AppCommand command) => Shortcuts.ContainsKey(command.ToString())
        ? null : AvailableDefault(command, DefaultShortcutAlias(command));

    private string? AvailableDefault(AppCommand owner, string? gesture) =>
        gesture is not null && Shortcuts.Any(entry => entry.Value == gesture && entry.Key != owner.ToString()) ? null : gesture;

    private static string? DefaultShortcutAlias(AppCommand command) => EditorShortcuts.Definitions[command].Alias;

    public bool ShortcutMatches(AppCommand command, KeyEventArgs args) => ShortcutMatches(command, Gesture(args));
    public bool ShortcutMatches(AppCommand command, string actual) =>
        actual.Length > 0 && (Shortcut(command) == actual || ShortcutAlias(command) == actual);

    public static string Gesture(KeyEventArgs args) => Gesture(KeyboardProfiles.Position(args), args.KeyModifiers);

    public static string Gesture(string position, KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") +
        (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") +
        (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") +
        (modifiers.HasFlag(KeyModifiers.Meta) ? "Meta+" : "") + position;
}

public sealed partial class EditorView
{
    private readonly AppSettings settings;
    private Control? settingsScreen;
    private event Action? KeyboardLayoutChanged;

    public void DesktopKeyboardLayoutChanged() => KeyboardLayoutChanged?.Invoke();

    private void WatchKeyboardLayout(Control control, Action refresh)
    {
        control.AttachedToVisualTree += (_, _) =>
        {
            KeyboardLayoutChanged += refresh;
            refresh();
        };
        control.DetachedFromVisualTree += (_, _) => KeyboardLayoutChanged -= refresh;
    }

    private sealed class KeyboardLayoutChoice(string label) : INotifyPropertyChanged
    {
        private string text = label;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Text
        {
            get => text;
            set
            {
                if (text == value) return;
                text = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }

        public override string ToString() => Text;
    }

    private void ApplyScriptDefaults()
    {
        timeline.ConfirmTrackRemoval = settings.ConfirmTrackRemoval;
        if (scriptZoom is not null) scriptZoom.Value = settings.ScriptZoom;
        script.WordWrap = settings.WordWrap;
        SetScriptMode(settings.DefaultScriptMode);
    }

    internal void ShowSettings()
    {
        CloseSourcePreview();
        replacementPicker?.Cancel();
        if (settingsScreen is not null && settingsLanguage != EditorStrings.Language)
        { editorLayers.Children.Remove(settingsScreen); settingsScreen = null; }
        settingsScreen ??= BuildSettings();
        settingsScreen.IsVisible = true;
        WorkspaceToolbar.SetActive(toolbar.Settings, true);
        settingsScreen.Focusable = true;
        settingsScreen.Focus();
        UpdatePreviewVisibility();
    }

    private void CloseSettings()
    {
        if (settingsScreen?.IsVisible != true) return;
        settingsScreen.IsVisible = false;
        WorkspaceToolbar.SetActive(toolbar.Settings, false);
        UpdatePreviewVisibility();
        if (projects.IsVisible) { projects.Focusable = true; projects.Focus(); }
        else RestoreWorkspaceFocus();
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
        var categories = compact ? new[] { "Interface", "Script", "Saving" } : new[] { "Interface", "Script", "Saving", "Controls", "Input devices" };
        if (!categories.Contains(settingsCategory)) settingsCategory = "Interface";
        var navigation = new StackPanel { Orientation = compact ? Orientation.Horizontal : Orientation.Vertical, Spacing = 2 };
        var navButtons = new Dictionary<string, Button>();
        var heading = EditorTheme.Title("", 23);

        Control Row(string label, Control field, string help)
        {
            var title = EditorTheme.Label(L(label), 14);
            title.TextWrapping = TextWrapping.Wrap;
            var hint = L(help);
            var tip = EditorTheme.Button("?");
            tip.Width = tip.Height = tip.MinWidth = tip.MinHeight = 28;
            tip.Padding = new Thickness(0);
            tip.VerticalAlignment = VerticalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetName(tip, hint);
            ToolTip.SetTip(tip, hint);
            tip.Flyout = new Flyout { Content = new TextBlock { Text = hint, MaxWidth = 280, TextWrapping = TextWrapping.Wrap } };
            if (compact)
            {
                var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { title, tip } };
                Grid.SetColumn(tip, 1);
                return new StackPanel { Spacing = 6, Margin = new Thickness(0, 5), Children = { heading, field } };
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 12, MinHeight = 48,
                Children = { title, field, tip } };
            Grid.SetColumn(field, 1);
            field.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tip, 2);
            return row;
        }
        Control Page(Control content)
        {
            if (!compact) content.Margin = new Thickness(0, 0, 14, 0);
            return new Border
            {
                Background = EditorTheme.Panel, Padding = new Thickness(compact ? 14 : 22),
                Child = EditorTheme.DialogScroll(content)
            };
        }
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
        var follow = new CheckBox { IsChecked = settings.FollowTimeline };
        Avalonia.Automation.AutomationProperties.SetName(follow, L("Follow the playhead"));
        follow.IsCheckedChanged += (_, _) =>
        {
            timeline.AutoFollow = settings.FollowTimeline = follow.IsChecked == true;
            settings.Save();
        };
        var confirm = new CheckBox { IsChecked = settings.ConfirmTrackRemoval };
        Avalonia.Automation.AutomationProperties.SetName(confirm, L("Confirm track deletion"));
        confirm.IsCheckedChanged += (_, _) =>
        {
            timeline.ConfirmTrackRemoval = settings.ConfirmTrackRemoval = confirm.IsChecked == true;
            settings.Save();
        };
        var interfacePage = Page(new StackPanel { Spacing = 8, Children = {
            Row("Language", language, "Choose the application language."),
            Row("Confirm track deletion", confirm, "Ask before removing a track that contains clips."),
            Row("Follow the playhead", follow, "Follow playback when the playhead leaves the timeline view. Manual scrolling suspends following for three seconds."),
            new Separator { Margin = new Thickness(0, 8) },
            EditorTheme.Label($"Animastory  v{typeof(EditorView).Assembly.GetName().Version!.ToString(3)}", 13)
        } });

        string[] modeValues = ["Live Preview", "Source", "Reading"];
        var mode = new ComboBox { ItemsSource = modeValues.Select(L).ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(modeValues, settings.DefaultScriptMode)), HorizontalAlignment = HorizontalAlignment.Stretch };
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            var value = modeValues[mode.SelectedIndex];
            settings.DefaultScriptMode = value; settings.Save(); SetScriptMode(value);
        };
        var zoom = new EditorNumberBox { Minimum = 60, Maximum = 180, Increment = 10, Value = settings.ScriptZoom,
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

        string[] saveModes = ["Timed", "Manual", "After each action"];
        var saveMode = new ComboBox { ItemsSource = saveModes.Select(L).ToArray(), SelectedIndex = Array.IndexOf(saveModes, settings.AutosaveMode), HorizontalAlignment = HorizontalAlignment.Stretch };
        var saveMinutes = new EditorNumberBox { Minimum = 1, Maximum = 1440, Value = settings.AutosaveMinutes, FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        saveMinutes.IsEnabled = settings.AutosaveMode == "Timed";
        saveMode.SelectionChanged += (_, _) =>
        {
            if (saveMode.SelectedIndex < 0) return;
            settings.AutosaveMode = saveModes[saveMode.SelectedIndex];
            saveMinutes.IsEnabled = settings.AutosaveMode == "Timed";
            settings.Save();
        };
        saveMinutes.ValueChanged += (_, e) => { if (e.NewValue is decimal value) { settings.AutosaveMinutes = (int)value; settings.Save(); } };
        var backups = new CheckBox { IsChecked = settings.BackupsEnabled };
        var backupLimit = new EditorNumberBox { Minimum = 0, Maximum = 1000, Value = settings.BackupLimit, FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        backupLimit.IsEnabled = settings.BackupsEnabled;
        backups.IsCheckedChanged += (_, _) =>
        {
            backupLimit.IsEnabled = settings.BackupsEnabled = backups.IsChecked == true;
            settings.Save();
        };
        backupLimit.ValueChanged += (_, e) => { if (e.NewValue is decimal value) { settings.BackupLimit = (int)value; settings.Save(); } };
        var savingPage = Page(new StackPanel { Spacing = 8, Children = {
            Row("Autosave", saveMode, "Choose when to save project changes."),
            Row("Autosave interval (minutes)", saveMinutes, "Save timed changes at this interval."),
            Row("Project backups", backups, "Keep earlier project states for recovery."),
            Row("Maximum backups", backupLimit, "Maximum saved backups per project. Zero keeps all backups.")
        } });

        Control? controlsPage = null;
        Control? devicesPage = null;
        Control BuildDevices()
        {
            var profiles = KeyboardProfiles.Names;
            string AutoLabel() => EditorStrings.Format("Auto ({0})", KeyboardProfiles.Current().Name);
            var auto = new KeyboardLayoutChoice(AutoLabel());
            var template = new FuncDataTemplate<KeyboardLayoutChoice>((choice, _) =>
            {
                var name = new TextBlock();
                name.Bind(TextBlock.TextProperty, new Binding(nameof(KeyboardLayoutChoice.Text)) { Source = choice });
                return name;
            });
            var items = profiles.Select(profile => new ComboBoxItem
            {
                Classes = { "keyboard-profile" },
                Content = profile == KeyboardProfiles.Auto ? auto : new KeyboardLayoutChoice(profile),
                ContentTemplate = template
            }).ToArray();
            var layout = new ComboBox
            {
                Classes = { "keyboard-layout" }, ItemsSource = items,
                SelectionBoxItemTemplate = template,
                MaxDropDownHeight = 370, HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = EditorTheme.Surface, BorderBrush = EditorTheme.Frame, Foreground = EditorTheme.Text,
                SelectedIndex = Math.Max(0, profiles.ToList().IndexOf(settings.KeyboardLayout))
            };
            Avalonia.Automation.AutomationProperties.SetName(layout, L("Keyboard layout"));
            WatchKeyboardLayout(layout, () => auto.Text = AutoLabel());
            layout.SelectionChanged += (_, _) =>
            {
                if (layout.SelectedIndex < 0 || layout.SelectedIndex >= profiles.Count) return;
                settings.KeyboardLayout = profiles[layout.SelectedIndex];
                settings.Save();
                controlsPage = null;
            };
            var fields = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    EditorTheme.Title(L("Keyboard"), 16),
                    Row("Keyboard layout", layout, "Use the active keyboard layout or choose the layout shown in the diagram.")
                }
            };
            return Page(new Border
            {
                Background = EditorTheme.Surface, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 11), Child = fields
            });
        }
        void SelectCategory(string category)
        {
            settingsCategory = category;
            heading.Text = L(category);
            detail.Content = category switch
            {
                "Script" => scriptPage,
                "Saving" => savingPage,
                "Controls" => controlsPage ??= Page(BuildControlsPage()),
                "Input devices" => devicesPage ??= BuildDevices(),
                _ => interfacePage
            };
            foreach (var (key, button) in navButtons)
            {
                button.Background = key == category ? EditorTheme.Selection : Brushes.Transparent;
                button.Foreground = EditorTheme.Text;
            }
        }
        foreach (var category in categories)
        {
            var button = EditorTheme.Button(L(category), quiet: true);
            button.CornerRadius = new CornerRadius(0);
            button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            button.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            button.MinWidth = compact ? 95 : 0;
            button.Click += (_, _) => SelectCategory(category);
            navButtons.Add(category, button); navigation.Children.Add(button);
        }
        SelectCategory(settingsCategory);
        var close = compact ? WorkspaceToolbar.DockButton(L("Close settings"), EditorIcons.Create(EditorIcon.Close))
            : EditorStrings.Button("Back", quiet: true);
        close.Click += (_, _) => CloseSettings();
        Control content;
        if (compact)
        {
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { EditorTheme.Title(L("Settings"), 24), close } };
            Grid.SetColumn(close, 1);
            var navScroll = new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            detail.VerticalContentAlignment = VerticalAlignment.Top;
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 10, Margin = new Thickness(15, 16), Children = { header, navScroll, detail } };
            Grid.SetRow(navScroll, 1); Grid.SetRow(detail, 2); content = grid;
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
