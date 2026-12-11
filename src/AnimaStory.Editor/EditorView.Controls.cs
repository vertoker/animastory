using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

public static class ControlShortcutFilter
{
    public static bool Matches(string binding, string? key, IReadOnlyCollection<string> modifiers)
    {
        if (string.IsNullOrEmpty(binding)) return key is null && modifiers.Count == 0;
        var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (key is not null && !string.Equals(parts.LastOrDefault(), key, StringComparison.OrdinalIgnoreCase)) return false;
        return modifiers.All(modifier => parts.Contains(modifier, StringComparer.OrdinalIgnoreCase));
    }
}

public sealed partial class EditorView
{
    private Control BuildControlsPage()
    {
        string L(string value) => EditorStrings.Get(value);
        var search = new TextBox { PlaceholderText = L("Search shortcuts") };
        var notice = EditorTheme.Label(L("Click a shortcut to change it. Escape cancels and Backspace clears it."));
        notice.TextWrapping = TextWrapping.Wrap;
        var filterLabel = EditorTheme.Label("");
        filterLabel.TextWrapping = TextWrapping.Wrap;
        var rows = new StackPanel { Spacing = 3 };
        var keyButtons = new Dictionary<string, Button>();
        var modifiers = new HashSet<string>(StringComparer.Ordinal);
        var modifierButtons = new Dictionary<string, Button>();
        string? selectedKey = null;
        bool mouseSelected = false;
        var mouseButtons = new List<Button>();
        var keyboard = new StackPanel { Spacing = 4 };
        var mouse = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var groups = new[]
        {
            (Title: "Script formatting", Commands: new[] { AppCommand.Bold, AppCommand.Italic }),
            (Title: "Script view", Commands: new[] { AppCommand.ZoomIn, AppCommand.ZoomOut, AppCommand.ResetZoom, AppCommand.ToggleReading })
        };
        string Name(AppCommand command) => command switch
        {
            AppCommand.ZoomIn => "Increase script size", AppCommand.ZoomOut => "Decrease script size",
            AppCommand.ResetZoom => "Reset script size", AppCommand.ToggleReading => "Toggle reading view", _ => command.ToString()
        };
        string DisplayBinding(string value) => string.IsNullOrEmpty(value) ? L("Unassigned") :
            value.Replace("OemPlus", "+").Replace("OemMinus", "−").Replace("D0", "0");
        void Refresh()
        {
            var candidates = Enum.GetValues<AppCommand>().Where(command => ControlShortcutFilter.Matches(settings.Shortcut(command), null, modifiers)).ToArray();
            foreach (var (key, button) in keyButtons)
            {
                var assigned = candidates.Any(command => ControlShortcutFilter.Matches(settings.Shortcut(command), key, modifiers));
                button.Background = key == selectedKey && !mouseSelected ? EditorTheme.Accent : assigned ? EditorTheme.AccentSurface : EditorTheme.Surface;
                button.Foreground = key == selectedKey && !mouseSelected ? EditorTheme.OnAccent : assigned ? EditorTheme.Accent : EditorTheme.Text;
            }
            foreach (var (modifier, button) in modifierButtons)
            {
                var active = modifiers.Contains(modifier);
                button.Background = active ? EditorTheme.Accent : EditorTheme.Surface;
                button.Foreground = active ? EditorTheme.OnAccent : EditorTheme.Text;
            }
            foreach (var button in mouseButtons)
            {
                var active = mouseSelected && Equals(button.Tag, selectedKey);
                button.Background = active ? EditorTheme.Accent : EditorTheme.Surface;
                button.Foreground = active ? EditorTheme.OnAccent : EditorTheme.Text;
            }
            filterLabel.Text = selectedKey is null && modifiers.Count == 0 ? L("All shortcuts") :
                L("Filter by shortcut") + " · " + string.Join(" + ", modifiers.Concat(selectedKey is null ? [] :
                    [mouseSelected ? L(selectedKey) : DisplayBinding(selectedKey)]));
            rows.Children.Clear();
            var count = 0;
            foreach (var (group, commands) in groups)
            {
                var matching = commands.Where(command => !mouseSelected && ControlShortcutFilter.Matches(settings.Shortcut(command), selectedKey, modifiers) &&
                    L(Name(command)).Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matching.Length == 0) continue;
                rows.Children.Add(EditorTheme.Title(L(group), 15));
                foreach (var command in matching)
                {
                    count++;
                    string Display() => DisplayBinding(settings.Shortcut(command));
                    var binding = EditorTheme.Button(Display());
                    binding.MinWidth = 120;
                    bool capturing = false;
                    binding.Click += (_, _) => { capturing = true; binding.Content = L("Press keys…"); binding.Focus(); };
                    binding.KeyDown += (_, e) =>
                    {
                        if (!capturing) return;
                        e.Handled = true;
                        if (e.Key == Avalonia.Input.Key.Escape) { capturing = false; binding.Content = Display(); return; }
                        if (e.Key == Avalonia.Input.Key.Back) { settings.Shortcuts[command.ToString()] = ""; settings.Save(); capturing = false; notice.Text = L("Shortcut cleared."); Refresh(); return; }
                        if (e.Key is Avalonia.Input.Key.LeftCtrl or Avalonia.Input.Key.RightCtrl or Avalonia.Input.Key.LeftShift or Avalonia.Input.Key.RightShift or Avalonia.Input.Key.LeftAlt or Avalonia.Input.Key.RightAlt or Avalonia.Input.Key.LWin or Avalonia.Input.Key.RWin) return;
                        if ((e.KeyModifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Alt | Avalonia.Input.KeyModifiers.Meta)) == 0) { notice.Text = L("Use Ctrl, Alt, or the system key with another key."); return; }
                        var gesture = AppSettings.Gesture(e);
                        if (Enum.GetValues<AppCommand>().Any(other => other != command && settings.Shortcut(other) == gesture)) { notice.Text = L("That shortcut is already assigned."); return; }
                        settings.Shortcuts[command.ToString()] = gesture; settings.Save(); capturing = false; notice.Text = L("Shortcut saved."); Refresh();
                    };
                    binding.LostFocus += (_, _) => { capturing = false; binding.Content = Display(); };
                    var resetOne = EditorTheme.Button(L("Reset"));
                    resetOne.Click += (_, _) =>
                    {
                        var gesture = AppSettings.DefaultShortcut(command);
                        if (Enum.GetValues<AppCommand>().Any(other => other != command && settings.Shortcut(other) == gesture)) { notice.Text = L("The default shortcut is already assigned."); return; }
                        settings.Shortcuts.Remove(command.ToString()); settings.Save(); notice.Text = L("Shortcut restored."); Refresh();
                    };
                    var label = EditorTheme.Label(L(Name(command)), 14); label.TextWrapping = TextWrapping.Wrap;
                    var fields = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { binding, resetOne } };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10,
                        MinHeight = 48, Children = { label, fields } };
                    Grid.SetColumn(fields, 1); rows.Children.Add(row);
                }
            }
            if (count == 0) rows.Children.Add(EditorTheme.Label(L(mouseSelected ? "No configurable mouse shortcuts." : "No matching shortcuts.")));
        }
        var physicalRows = new[]
        {
            new[] { ("Escape", "Esc", 38d), ("F1", "F1", 31d), ("F2", "F2", 31d), ("F3", "F3", 31d),
                ("F4", "F4", 31d), ("F5", "F5", 31d), ("F6", "F6", 31d), ("F7", "F7", 31d),
                ("F8", "F8", 31d), ("F9", "F9", 31d), ("F10", "F10", 31d), ("F11", "F11", 31d), ("F12", "F12", 31d) },
            Enumerable.Range(1, 10).Select(n => $"D{n % 10}")
                .Zip(Enumerable.Range(1, 10), (key, n) => (key, $"{n % 10}", 31d))
                .Concat([("OemMinus", "−", 31d), ("OemPlus", "+", 31d), ("Back", "⌫", 38d)]).ToArray(),
            new[] { ("Tab", "Tab", 39d) }.Concat(LetterKeys("QWERTYUIOP"))
                .Concat([("OemOpenBrackets", "[", 31d), ("OemCloseBrackets", "]", 31d)]).ToArray(),
            new[] { ("Capital", "Caps", 48d) }.Concat(LetterKeys("ASDFGHJKL"))
                .Concat([("OemSemicolon", ";", 31d), ("OemQuotes", "'", 31d), ("Enter", "↵", 38d)]).ToArray(),
            new[] { ("OemBackslash", "\\", 38d) }.Concat(LetterKeys("ZXCVBNM"))
                .Concat([("OemComma", ",", 31d), ("OemPeriod", ".", 31d), ("OemQuestion", "/", 31d)]).ToArray()
        };
        foreach (var line in physicalRows)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var (key, label, width) in line)
            {
                row.Children.Add(KeyButton(key, label, width));
            }
            keyboard.Children.Add(row);
        }
        var modifierRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (key, caption) in new[] { ("Ctrl", "Ctrl"), ("Alt", "Alt"), ("Shift", "Shift"), ("Meta", OperatingSystem.IsMacOS() ? "⌘" : "Win") })
        {
            var button = EditorTheme.Button(caption); button.MinHeight = 32; button.Padding = new Thickness(10, 4);
            Avalonia.Automation.AutomationProperties.SetName(button, key == "Meta" ? L("Platform key") : key);
            button.Click += (_, _) => { if (!modifiers.Add(key)) modifiers.Remove(key); mouseSelected = false; Refresh(); };
            modifierButtons.Add(key, button); modifierRow.Children.Add(button);
        }
        modifierRow.Children.Insert(3, KeyButton("Space", "Space", 130));
        keyboard.Children.Add(modifierRow);
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { KeyButton("Left", "←", 31), KeyButton("Up", "↑", 31), KeyButton("Down", "↓", 31), KeyButton("Right", "→", 31),
                KeyButton("Home", "Home", 47), KeyButton("End", "End", 40), KeyButton("PageUp", "PgUp", 43),
                KeyButton("PageDown", "PgDn", 43), KeyButton("Insert", "Ins", 35), KeyButton("Delete", "Del", 35) } };
        keyboard.Children.Add(arrows);
        foreach (var (glyph, name) in new[] { ("L", "Left mouse button"), ("M", "Middle mouse button"), ("R", "Right mouse button"), ("↕", "Mouse wheel") })
        {
            var button = EditorTheme.Button(glyph); button.Width = 42; button.Height = 42; button.MinWidth = button.MinHeight = 0; button.Padding = new Thickness(0); button.Tag = name;
            Avalonia.Automation.AutomationProperties.SetName(button, L(name)); ToolTip.SetTip(button, L(name));
            button.Click += (_, _) => { selectedKey = mouseSelected && selectedKey == name ? null : name; mouseSelected = selectedKey is not null; Refresh(); };
            mouseButtons.Add(button); mouse.Children.Add(button);
        }
        var clear = EditorTheme.Button(L("Clear filter")); clear.HorizontalAlignment = HorizontalAlignment.Left;
        clear.Click += (_, _) => { selectedKey = null; mouseSelected = false; modifiers.Clear(); search.Clear(); Refresh(); };
        var reset = EditorTheme.Button(L("Restore default shortcuts")); reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Click += (_, _) => { settings.Shortcuts.Clear(); settings.Save(); notice.Text = L("Default shortcuts restored."); Refresh(); };
        search.TextChanged += (_, _) => Refresh();
        Refresh();
        var instructions = EditorTheme.Label(L("Click a key to filter shortcuts. Toggle modifiers to inspect a combination."));
        instructions.TextWrapping = TextWrapping.Wrap;
        var mouseDiagram = new Border { Background = EditorTheme.Canvas, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Left, Child = mouse };
        var keyboardDiagram = new Border { Background = EditorTheme.Canvas, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8),
            Child = new ScrollViewer { Content = keyboard, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
        var diagrams = new StackPanel { Spacing = 10, Children =
        {
            EditorTheme.Title(L("Keyboard and mouse"), 17), instructions, keyboardDiagram, mouseDiagram, filterLabel, clear
        } };
        var bindings = new StackPanel { Spacing = 10, Children = { search, notice, rows, new Separator(), reset } };
        var layout = new Grid { RowSpacing = 18, ColumnSpacing = 18, Children = { diagrams, bindings } };
        void Arrange(bool wide)
        {
            layout.ColumnDefinitions = new ColumnDefinitions(wide ? "510,*" : "*");
            layout.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
            Grid.SetColumn(bindings, wide ? 1 : 0);
            Grid.SetRow(bindings, wide ? 0 : 1);
        }
        var sideBySide = false;
        Arrange(sideBySide);
        layout.SizeChanged += (_, args) =>
        {
            var wide = args.NewSize.Width >= 805;
            if (wide == sideBySide) return;
            sideBySide = wide;
            Arrange(wide);
        };
        return layout;

        static IEnumerable<(string, string, double)> LetterKeys(string keys) =>
            keys.Select(letter => (letter.ToString(), letter.ToString(), 31d));

        Button KeyButton(string key, string label, double width)
        {
            var button = EditorTheme.Button(label);
            button.Width = width;
            button.Height = 32;
            button.MinWidth = button.MinHeight = 0;
            button.Padding = new Thickness(0);
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            button.Click += (_, _) => { selectedKey = !mouseSelected && selectedKey == key ? null : key; mouseSelected = false; Refresh(); };
            keyButtons.Add(key, button);
            return button;
        }
    }
}
