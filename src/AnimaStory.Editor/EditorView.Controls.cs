using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using InputKey = Avalonia.Input.Key;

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
        var notice = EditorTheme.Label("");
        notice.IsVisible = false;
        notice.TextWrapping = TextWrapping.Wrap;
        void Status(string text) { notice.Text = L(text); notice.IsVisible = true; }
        var filterLabel = EditorTheme.Label("", 13);
        filterLabel.TextWrapping = TextWrapping.Wrap;
        var clear = EditorTheme.Button(L("Clear filter"), quiet: true);
        clear.Content = EditorIcons.Create(EditorIcon.Close);
        clear.MinWidth = clear.MinHeight = 28;
        clear.Padding = new Thickness(4);
        Avalonia.Automation.AutomationProperties.SetName(clear, L("Clear filter"));
        var rows = new StackPanel { Spacing = 3 };
        var keyButtons = new List<(string Key, Button Button, Canvas Board)>();
        var modifiers = new HashSet<string>(StringComparer.Ordinal);
        var modifierButtons = new Dictionary<string, List<Button>>();
        string? selectedKey = null;
        bool mouseSelected = false;
        bool testing = false;
        var profile = settings.KeyboardLayout == KeyboardProfiles.Auto ? KeyboardProfiles.Current().Profile : settings.KeyboardLayout;
        var mouseButtons = new List<Button>();
        var legendFont = new FontFamily("Consolas, Menlo, monospace");
        Canvas Board(string asset, double width, double height)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://AnimaStory.Editor/Assets/Controls/{asset}.png"));
            var canvas = new Canvas { Width = width, Height = height };
            canvas.Children.Add(new Image { Width = width, Height = height, Source = new Bitmap(stream), Stretch = Stretch.Fill, IsHitTestVisible = false });
            return canvas;
        }
        var keyboard = Board("Keyboard", 620, 270);
        var numpad = Board("Numpad", 305, 200);
        var mouse = Board("Mouse", 157, 265);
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
        bool Matches(AppCommand command, string? position)
        {
            var key = position is null ? null : KeyboardProfiles.LogicalKey(profile, position);
            return ControlShortcutFilter.Matches(settings.Shortcut(command), key, modifiers) ||
                settings.ShortcutAlias(command) is { } alias && ControlShortcutFilter.Matches(alias, key, modifiers);
        }
        void Refresh()
        {
            var commands = Enum.GetValues<AppCommand>();
            foreach (var (key, button, _) in keyButtons)
            {
                var assigned = commands.Any(command => Matches(command, key));
                button.Background = key == selectedKey && !mouseSelected ? EditorTheme.Accent : assigned ? EditorTheme.AccentSurface : EditorTheme.Surface;
                button.Foreground = key == selectedKey && !mouseSelected ? EditorTheme.OnAccent : EditorTheme.Text;
            }
            foreach (var (modifier, buttons) in modifierButtons)
            foreach (var button in buttons)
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
            var hasSelection = selectedKey is not null || modifiers.Count > 0;
            clear.IsVisible = !testing && (hasSelection || !string.IsNullOrEmpty(search.Text));
            if (hasSelection)
            {
                var key = selectedKey is null ? [] : new[]
                {
                    mouseSelected ? L(selectedKey) : DisplayBinding(KeyboardProfiles.LogicalKey(profile, selectedKey))
                };
                var chord = string.Join(" + ", new[] { "Ctrl", "Alt", "Shift", "Meta" }.Where(modifiers.Contains).Concat(key));
                var actions = mouseSelected || selectedKey is null ? [] :
                    commands.Where(command => Matches(command, selectedKey)).Select(command => L(Name(command))).ToArray();
                filterLabel.Text = actions.Length > 0 ? chord + " · " + string.Join(", ", actions) : chord;
            }
            else
                filterLabel.Text = L(testing ? "Press keys or use the mouse. Escape stops the test." : "Select a control to see its actions");
            rows.Children.Clear();
            var count = 0;
            foreach (var (group, groupCommands) in groups)
            {
                var matching = groupCommands.Where(command => !mouseSelected && Matches(command, selectedKey) &&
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
                        if (e.Key == Avalonia.Input.Key.Back) { settings.Shortcuts[command.ToString()] = ""; settings.Save(); capturing = false; Status("Shortcut cleared."); Refresh(); return; }
                        if (e.Key is Avalonia.Input.Key.LeftCtrl or Avalonia.Input.Key.RightCtrl or Avalonia.Input.Key.LeftShift or Avalonia.Input.Key.RightShift or Avalonia.Input.Key.LeftAlt or Avalonia.Input.Key.RightAlt or Avalonia.Input.Key.LWin or Avalonia.Input.Key.RWin) return;
                        if ((e.KeyModifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Alt | Avalonia.Input.KeyModifiers.Meta)) == 0) { Status("Use Ctrl, Alt, or the system key with another key."); return; }
                        var gesture = AppSettings.Gesture(e);
                        if (commands.Any(other => other != command && (settings.Shortcut(other) == gesture || settings.ShortcutAlias(other) == gesture))) { Status("That shortcut is already assigned."); return; }
                        settings.Shortcuts[command.ToString()] = gesture; settings.Save(); capturing = false; Status("Shortcut saved."); Refresh();
                    };
                    binding.LostFocus += (_, _) => { capturing = false; binding.Content = Display(); };
                    var resetOne = EditorTheme.Button(L("Reset"));
                    resetOne.Click += (_, _) =>
                    {
                        var gesture = AppSettings.DefaultShortcut(command);
                        if (commands.Any(other => other != command && (settings.Shortcut(other) == gesture || settings.ShortcutAlias(other) == gesture))) { Status("The default shortcut is already assigned."); return; }
                        settings.Shortcuts.Remove(command.ToString()); settings.Save(); Status("Shortcut restored."); Refresh();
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
        void Place(Canvas board, Button button, double x, double y, double width, double height, bool keyboardKey = false)
        {
            if (keyboardKey && y >= 60)
            {
                const double scale = (611d - 15) / (597d - 15);
                x = 15 + (x - 15) * scale;
                width *= scale;
            }
            button.Width = width; button.Height = height;
            button.MinWidth = button.MinHeight = 0;
            button.Padding = new Thickness(0);
            button.FontFamily = legendFont;
            button.FontSize = 13;
            Canvas.SetLeft(button, x); Canvas.SetTop(button, y); board.Children.Add(button);
        }
        void Key(string key, string label, double x, double y, double width = 36, double height = 34, Canvas? board = null)
        {
            var button = EditorTheme.Button(label);
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            if (board is null && KeyboardProfiles.Legends(profile, key, label).Secondary is { } secondary)
            {
                var upper = new TextBlock { Text = label, FontSize = 13 };
                var lower = new TextBlock { Text = secondary, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
                var legends = new Grid { RowDefinitions = new RowDefinitions("*,*"), Margin = new Thickness(3, 0), Children = { upper, lower } };
                Grid.SetRow(lower, 1);
                button.Content = legends;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                ToolTip.SetTip(button, label + " / " + secondary);
            }
            button.Click += (_, _) => { selectedKey = !mouseSelected && selectedKey == key ? null : key; mouseSelected = false; Refresh(); };
            var target = board ?? keyboard;
            keyButtons.Add((key, button, target));
            Place(target, button, x, y, width, height, board is null);
        }
        void KeyRow(double x, double y, IEnumerable<(string Key, string Label)> keys)
        {
            foreach (var (key, label) in keys) { Key(key, label, x, y); x += 39; }
        }
        void Modifier(string key, string label, double x, double y, double width)
        {
            var button = EditorTheme.Button(label);
            Avalonia.Automation.AutomationProperties.SetName(button, key == "Meta" ? L("Platform key") : key);
            button.Click += (_, _) => { if (!modifiers.Add(key)) modifiers.Remove(key); mouseSelected = false; Refresh(); };
            if (!modifierButtons.TryGetValue(key, out var buttons)) modifierButtons.Add(key, buttons = []);
            buttons.Add(button);
            Place(keyboard, button, x, y, width, 34, true);
        }
        void DrawKeyboard()
        {
            keyboard.Children.RemoveRange(1, keyboard.Children.Count - 1);
            keyButtons.RemoveAll(item => item.Board == keyboard);
            modifierButtons.Clear();
            var geometry = KeyboardProfiles.Geometry(profile);
            var iso = geometry != KeyboardGeometry.Ansi;
            var jis = geometry == KeyboardGeometry.Jis;
            var narrowShift = geometry is KeyboardGeometry.Jis or KeyboardGeometry.Abnt2;
            Key("Escape", "Esc", 15, 15, 36, 30);
            for (var index = 0; index < 12; index++)
            {
                var x = index < 4 ? 71 + index * 44 : index < 8 ? 257 + (index - 4) * 44 : 443 + (index - 8) * 44;
                Key("F" + (index + 1), "F" + (index + 1), x, 15, 36, 30);
            }
            KeyRow(15, 60, new[] { ("OemTilde", "`"), ("D1", "1"), ("D2", "2"), ("D3", "3"), ("D4", "4"), ("D5", "5"),
                ("D6", "6"), ("D7", "7"), ("D8", "8"), ("D9", "9"), ("D0", "0"), ("OemMinus", "-"), ("OemPlus", "=") });
            Key("Back", "Bksp", jis ? 561 : 522, 60, jis ? 36 : 75);
            if (jis) Key("IntlYen", "¥", 522, 60);
            Key("Tab", "Tab", 15, 99, 56);
            KeyRow(76, 99, "QWERTYUIOP".Select(c => (c.ToString(), c.ToString())).Concat([("OemOpenBrackets", "["), ("OemCloseBrackets", "]")]));
            if (!iso) Key("OemPipe", "\\", 545, 99, 52);
            Key("Capital", "Caps", 15, 138, 68);
            KeyRow(88, 138, "ASDFGHJKL".Select(c => (c.ToString(), c.ToString())).Concat([("OemSemicolon", ";"), ("OemQuotes", "'")]));
            if (iso)
            {
                Key("Enter", "Ent", 545, 99, 52, 73);
                Key("OemPipe", "\\", 517, 138, 24);
                Key("OemBackslash", jis ? "\\" : "<", 68, 177);
            }
            else
                Key("Enter", "Enter", 517, 138, 80);
            Modifier("Shift", iso ? "⇧" : "Shift", 15, 177, iso ? 49 : 88);
            KeyRow(108, 177, "ZXCVBNM".Select(c => (c.ToString(), c.ToString())).Concat([("OemComma", ","), ("OemPeriod", "."), ("OemQuestion", "/")]));
            if (narrowShift)
                Key("IntlRo", jis ? "\\" : "/", 498, 177, 32);
            Modifier("Shift", "Shift", narrowShift ? 534 : 498, 177, narrowShift ? 63 : 99);
            Modifier("Ctrl", "Ctrl", 15, 216, 56);
            var platform = OperatingSystem.IsMacOS() ? "⌘" : "Sup";
            Modifier("Meta", platform, 75, 216, 45);
            Modifier("Alt", "Alt", 124, 216, 51);
            Key("Space", "Space", jis ? 221 : 179, 216, jis ? 123 : 208);
            if (jis)
            {
                Key("ImeNonConvert", "無変", 179, 216, 38);
                Key("ImeConvert", "変換", 348, 216, 39);
                Key("KanaMode", "かな", 391, 216, 51);
            }
            else
                Modifier("Alt", "Alt", 391, 216, 51);
            Modifier("Meta", platform, 446, 216, 45);
            Key("Apps", "Menu", 495, 216, 45);
            Modifier("Ctrl", "Ctrl", 544, 216, 53);
        }
        DrawKeyboard();
        void NumpadRow(double x, double y, double spacing, params (string Key, string Label)[] keys)
        {
            foreach (var (key, label) in keys)
            {
                Key(key, label, x, y, board: numpad);
                x += spacing;
            }
        }
        NumpadRow(7, 5, 40, ("PrintScreen", "Prt"), ("Scroll", "Scr"), ("Pause", "Pau"));
        NumpadRow(7, 44, 40, ("Insert", "Ins"), ("Home", "Hm"), ("PageUp", "Pg↑"));
        NumpadRow(7, 83, 40, ("Delete", "Del"), ("End", "End"), ("PageDown", "Pg↓"));
        Key("Up", "↑", 47, 122, board: numpad);
        NumpadRow(7, 161, 40, ("Left", "←"), ("Down", "↓"), ("Right", "→"));
        NumpadRow(145, 5, 39, ("NumLock", "Num"), ("Divide", "/"), ("Multiply", "*"), ("Subtract", "−"));
        NumpadRow(145, 44, 39, ("NumPad7", "7"), ("NumPad8", "8"), ("NumPad9", "9"));
        NumpadRow(145, 83, 39, ("NumPad4", "4"), ("NumPad5", "5"), ("NumPad6", "6"));
        NumpadRow(145, 122, 39, ("NumPad1", "1"), ("NumPad2", "2"), ("NumPad3", "3"));
        Key("Add", "+", 262, 44, 36, 73, numpad);
        Key("NumPad0", "0", 145, 161, 75, board: numpad);
        Key("Decimal", ".", 223, 161, board: numpad);
        Key("NumPadEnter", "Ent", 262, 122, 36, 73, numpad);
        foreach (var (glyph, name, x, y, width, height) in new[]
        {
            ("L", "Left mouse button", 19d, 38d, 43d, 54d), ("M", "Middle mouse button", 62d, 45d, 33d, 43d),
            ("R", "Right mouse button", 95d, 38d, 43d, 54d), ("↕", "Mouse wheel", 60d, 97d, 38d, 34d),
            ("→", "Mouse forward button", 11d, 110d, 39d, 33d), ("←", "Mouse back button", 11d, 146d, 39d, 33d)
        })
        {
            var button = EditorTheme.Button(glyph); button.Tag = name;
            Avalonia.Automation.AutomationProperties.SetName(button, L(name)); ToolTip.SetTip(button, L(name));
            button.Click += (_, _) => { selectedKey = mouseSelected && selectedKey == name ? null : name; mouseSelected = selectedKey is not null; Refresh(); };
            mouseButtons.Add(button); Place(mouse, button, x, y, width, height);
        }
        void ClearSelection()
        {
            selectedKey = null;
            mouseSelected = false;
            modifiers.Clear();
        }
        clear.Click += (_, _) => { ClearSelection(); search.Clear(); Refresh(); };
        var reset = EditorTheme.Button(L("Reset device"));
        reset.Click += (_, _) =>
        {
            settings.Shortcuts.Clear();
            settings.Save();
            ClearSelection();
            search.Clear();
            Status("Default shortcuts restored.");
            Refresh();
        };
        var test = EditorTheme.Button(L("Test input"));
        var help = EditorTheme.Button("?");
        help.Width = help.MinWidth = 32;
        help.Padding = new Thickness(0);
        var helpText = L("Click a key to filter shortcuts. Toggle modifiers to inspect a combination.") + "\n\n" +
            L("Click a shortcut to change it. Escape cancels and Backspace clears it.");
        Avalonia.Automation.AutomationProperties.SetName(help, L("Keyboard and mouse"));
        ToolTip.SetTip(help, helpText);
        help.Flyout = new Flyout { Content = new TextBlock { Text = helpText, MaxWidth = 300, TextWrapping = TextWrapping.Wrap } };
        var lowerBoards = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 12,
            Children =
            {
                new Viewbox { Width = 370, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Child = numpad },
                new Viewbox { Width = 145, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Child = mouse }
            }
        };
        var devices = new StackPanel { Width = 620, Spacing = 0, Children = { keyboard, lowerBoards } };
        var diagram = new Viewbox { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch, Child = devices };
        var caption = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            MinHeight = 32, Margin = new Thickness(6, 0), Children = { filterLabel, clear }
        };
        Grid.SetColumn(clear, 1);
        var panel = new Border
        {
            Focusable = true, Background = EditorTheme.Canvas,
            BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 8),
            Child = new StackPanel { Spacing = 6, Children = { diagram, caption } }
        };
        Avalonia.Automation.AutomationProperties.SetName(panel, L("Keyboard and mouse"));
        void SetTesting(bool active)
        {
            testing = active;
            test.Content = L(active ? "Stop test" : "Test input");
            ToolTip.SetTip(test, test.Content);
            test.Focusable = !active;
            panel.BorderBrush = active ? EditorTheme.Accent : EditorTheme.Frame;
            if (active)
            {
                ClearSelection();
                search.Clear();
                panel.Focus();
            }
            Refresh();
        }
        test.Click += (_, _) => SetTesting(!testing);
        panel.LostFocus += (_, _) => { if (testing) SetTesting(false); };
        void ObserveModifiers(KeyModifiers flags)
        {
            modifiers.Clear();
            if (flags.HasFlag(KeyModifiers.Control)) modifiers.Add("Ctrl");
            if (flags.HasFlag(KeyModifiers.Alt)) modifiers.Add("Alt");
            if (flags.HasFlag(KeyModifiers.Shift)) modifiers.Add("Shift");
            if (flags.HasFlag(KeyModifiers.Meta)) modifiers.Add("Meta");
        }
        panel.KeyDown += (_, e) =>
        {
            if (!testing) return;
            e.Handled = true;
            if (e.Key == InputKey.Escape) { SetTesting(false); test.Focus(); return; }
            ObserveModifiers(e.KeyModifiers);
            var modifier = e.Key switch
            {
                InputKey.LeftCtrl or InputKey.RightCtrl => "Ctrl",
                InputKey.LeftAlt or InputKey.RightAlt => "Alt",
                InputKey.LeftShift or InputKey.RightShift => "Shift",
                InputKey.LWin or InputKey.RWin => "Meta",
                _ => null
            };
            if (modifier is not null) modifiers.Add(modifier);
            selectedKey = modifier is null ? KeyboardProfiles.Position(e) : null;
            mouseSelected = false;
            Refresh();
        };
        void ObserveMouse(string name, KeyModifiers flags)
        {
            ObserveModifiers(flags);
            selectedKey = name;
            mouseSelected = true;
            Refresh();
        }
        panel.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!testing) return;
            var name = e.GetCurrentPoint(panel).Properties.PointerUpdateKind switch
            {
                PointerUpdateKind.LeftButtonPressed => "Left mouse button",
                PointerUpdateKind.MiddleButtonPressed => "Middle mouse button",
                PointerUpdateKind.RightButtonPressed => "Right mouse button",
                PointerUpdateKind.XButton1Pressed => "Mouse back button",
                PointerUpdateKind.XButton2Pressed => "Mouse forward button",
                _ => null
            };
            if (name is null) return;
            e.Handled = true;
            ObserveMouse(name, e.KeyModifiers);
        }, RoutingStrategies.Tunnel);
        panel.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!testing) return;
            e.Handled = true;
            ObserveMouse("Mouse wheel", e.KeyModifiers);
        }, RoutingStrategies.Tunnel);
        if (settings.KeyboardLayout == KeyboardProfiles.Auto)
        {
            var detect = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            detect.Tick += (_, _) =>
            {
                if (!panel.IsEffectivelyVisible) return;
                var next = KeyboardProfiles.Current().Profile;
                if (next == profile) return;
                profile = next;
                DrawKeyboard();
                Refresh();
            };
            panel.AttachedToVisualTree += (_, _) => detect.Start();
            panel.DetachedFromVisualTree += (_, _) => detect.Stop();
        }
        foreach (var button in new[] { reset, test, help }) button.MinHeight = 32;
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { reset, test, help }
        };
        search.TextChanged += (_, _) => Refresh();
        Refresh();
        var diagrams = new StackPanel { Spacing = 8, Children = { panel, footer } };
        var bindings = new StackPanel { Spacing = 10, Children = { search, notice, rows } };
        var layout = new Grid { RowSpacing = 18, ColumnSpacing = 18, Children = { diagrams, bindings } };
        void Arrange(bool wide)
        {
            layout.ColumnDefinitions = new ColumnDefinitions(wide ? "3*,2*" : "*");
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

    }
}
