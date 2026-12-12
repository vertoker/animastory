using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using InputKey = Avalonia.Input.Key;

namespace Animastory;

public static class ControlShortcutFilter
{
    public static bool Matches(string binding, string? key, IReadOnlyCollection<string> modifiers, bool exact = false)
    {
        if (string.IsNullOrEmpty(binding)) return key is null && modifiers.Count == 0;
        var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (key is not null && !string.Equals(parts.LastOrDefault(), key, StringComparison.OrdinalIgnoreCase)) return false;
        if (exact && parts.Length != modifiers.Count + 1) return false;
        return modifiers.All(modifier => parts.Contains(modifier, StringComparer.OrdinalIgnoreCase));
    }
}

public sealed partial class EditorView
{
    private Func<PointerEventArgs, string, bool>? settingsPointerCapture;

    private Control BuildControlsPage()
    {
        string L(string value) => EditorStrings.Get(value);
        var search = new TextBox { PlaceholderText = L("Search shortcuts") };
        var notice = EditorTheme.Label("");
        notice.IsVisible = false;
        notice.TextWrapping = TextWrapping.Wrap;
        void Status(string text) { notice.Text = L(text); notice.IsVisible = true; }
        bool SaveShortcut(AppCommand command, string? value, string success)
        {
            var change = settings.ChangeShortcut(command, value);
            Status(change switch
            {
                ShortcutChange.Conflict => value is null ? "The default shortcut is already assigned." : "That shortcut is already assigned.",
                ShortcutChange.SaveFailed => "Could not save shortcut settings.",
                _ => success
            });
            return change == ShortcutChange.Saved;
        }
        var filterLabel = EditorTheme.Label("", 13);
        filterLabel.TextWrapping = TextWrapping.Wrap;
        var clear = EditorTheme.Button(L("Clear filter"), quiet: true);
        clear.Content = EditorIcons.Create(EditorIcon.Close);
        clear.MinWidth = clear.MinHeight = 28;
        clear.Padding = new Thickness(4);
        Avalonia.Automation.AutomationProperties.SetName(clear, L("Clear filter"));
        var rows = new StackPanel { Spacing = 3 };
        Button? recordingButton = null;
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
            using var stream = AssetLoader.Open(new Uri($"avares://Animastory.Editor/Assets/Controls/{asset}.png"));
            var canvas = new Canvas { Width = width, Height = height };
            canvas.Children.Add(new Image { Width = width, Height = height, Source = new Bitmap(stream), Stretch = Stretch.Fill, IsHitTestVisible = false });
            return canvas;
        }
        var keyboard = Board("Keyboard", 620, 270);
        var numpad = Board("Numpad", 305, 200);
        var mouse = Board("Mouse", 157, 265);
        var groups = EditorShortcuts.Definitions.GroupBy(entry => entry.Value.Group).ToArray();
        string Name(AppCommand command) => EditorShortcuts.Definitions[command].Label;
        string PositionLabel(string position) => EditorShortcuts.MouseLabel(position) is { } label
            ? L(label) : KeyboardProfiles.ShortcutLabel(position);
        string DisplayBinding(string value) => string.IsNullOrEmpty(value) ? L("Unassigned") :
            string.Join("+", value.Split('+').Select(PositionLabel));
        bool Matches(AppCommand command, string? position)
        {
            if (position == "MouseWheel") return Matches(command, "WheelUp") || Matches(command, "WheelDown");
            return ControlShortcutFilter.Matches(settings.Shortcut(command), position, modifiers, testing) ||
                settings.ShortcutAlias(command) is { } alias && ControlShortcutFilter.Matches(alias, position, modifiers, testing);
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
                var position = (string)button.Tag!;
                var active = mouseSelected && (position == selectedKey ||
                    position == "MouseWheel" && selectedKey is "WheelUp" or "WheelDown");
                var assigned = commands.Any(command => Matches(command, position));
                button.Background = active ? EditorTheme.Accent : assigned ? EditorTheme.AccentSurface : EditorTheme.Surface;
                button.Foreground = active ? EditorTheme.OnAccent : EditorTheme.Text;
            }
            var hasSelection = selectedKey is not null || modifiers.Count > 0;
            clear.IsVisible = !testing && (hasSelection || !string.IsNullOrEmpty(search.Text));
            if (hasSelection)
            {
                var key = selectedKey is null ? [] : new[]
                {
                    PositionLabel(selectedKey)
                };
                var chord = string.Join(" + ", new[] { "Ctrl", "Alt", "Shift", "Meta" }.Where(modifiers.Contains).Concat(key));
                var actions = selectedKey is null ? [] :
                    commands.Where(command => Matches(command, selectedKey)).Select(command => L(Name(command))).ToArray();
                filterLabel.Text = actions.Length > 0 ? chord + " · " + string.Join(", ", actions) : chord;
            }
            else
                filterLabel.Text = L(testing ? "Press keys or use the mouse. Escape stops the test." : "Select a control to see its actions");
            rows.Children.Clear();
            var count = 0;
            foreach (var group in groups)
            {
                var query = search.Text?.Trim() ?? "";
                var matching = group.Select(entry => entry.Key).Where(command => Matches(command, selectedKey) &&
                    (L(Name(command)).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        query.Length > 0 && (DisplayBinding(settings.Shortcut(command)).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            DisplayBinding(settings.ShortcutAlias(command) ?? "").Contains(query, StringComparison.OrdinalIgnoreCase)))).ToArray();
                if (matching.Length == 0) continue;
                rows.Children.Add(EditorTheme.Title(L(group.Key), 15));
                foreach (var command in matching)
                {
                    count++;
                    string Display() => DisplayBinding(settings.Shortcut(command));
                    var binding = EditorTheme.Button(Display());
                    binding.MinWidth = 120;
                    if (settings.ShortcutAlias(command) is { } alternate)
                        ToolTip.SetTip(binding, Display() + " / " + DisplayBinding(alternate));
                    bool capturing = false;
                    void StopRecording()
                    {
                        capturing = false;
                        binding.Content = Display();
                        if (recordingButton != binding) return;
                        recordingButton = null;
                        settingsPointerCapture = null;
                    }
                    void CapturePointer(string position, KeyModifiers modifiers)
                    {
                        if (!EditorShortcuts.CanBindPointer(position, modifiers))
                        {
                            Status("Use a modifier with this mouse button.");
                            return;
                        }
                        if (!SaveShortcut(command, AppSettings.Gesture(position, modifiers), "Shortcut saved.")) return;
                        StopRecording();
                        Refresh();
                    }
                    binding.Click += (_, _) =>
                    {
                        binding.Focus();
                        capturing = true;
                        recordingButton = binding;
                        settingsPointerCapture = (args, position) =>
                        {
                            if (!EditorShortcuts.CanBindPointer(position, args.KeyModifiers) &&
                                (args.Source is not Control origin || origin != binding &&
                                    !origin.GetVisualAncestors().Contains(binding))) return false;
                            CapturePointer(position, args.KeyModifiers);
                            return true;
                        };
                        binding.Content = L("Press keys…");
                        ToolTip.SetTip(binding, L("Press keys or use the mouse…"));
                    };
                    binding.AddHandler(KeyDownEvent, (_, e) =>
                    {
                        if (!capturing) return;
                        e.Handled = true;
                        if (e.Key == Avalonia.Input.Key.Escape) { StopRecording(); return; }
                        if (e.Key == Avalonia.Input.Key.Back && e.KeyModifiers == KeyModifiers.None)
                        {
                            if (SaveShortcut(command, "", "Shortcut cleared.")) { StopRecording(); Refresh(); }
                            return;
                        }
                        if (e.Key is Avalonia.Input.Key.LeftCtrl or Avalonia.Input.Key.RightCtrl or Avalonia.Input.Key.LeftShift or Avalonia.Input.Key.RightShift or Avalonia.Input.Key.LeftAlt or Avalonia.Input.Key.RightAlt or Avalonia.Input.Key.LWin or Avalonia.Input.Key.RWin) return;
                        if (!EditorShortcuts.CanBindKey(e)) { Status("Use Ctrl, Alt, or the system key with another key."); return; }
                        if (SaveShortcut(command, AppSettings.Gesture(e), "Shortcut saved.")) { StopRecording(); Refresh(); }
                    }, RoutingStrategies.Tunnel);
                    binding.LostFocus += (_, _) => StopRecording();
                    var resetOne = EditorTheme.Button(L("Reset"));
                    resetOne.Click += (_, _) => { if (SaveShortcut(command, null, "Shortcut restored.")) Refresh(); };
                    var label = EditorTheme.Label(L(Name(command)), 14); label.TextWrapping = TextWrapping.Wrap;
                    var fields = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { binding, resetOne } };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10,
                        MinHeight = 48, Children = { label, fields } };
                    Grid.SetColumn(fields, 1); rows.Children.Add(row);
                }
            }
            if (count == 0) rows.Children.Add(EditorTheme.Label(L("No matching shortcuts.")));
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
            ("L", "MouseLeft", 19d, 38d, 43d, 54d), ("M", "MouseMiddle", 62d, 45d, 33d, 43d),
            ("R", "MouseRight", 95d, 38d, 43d, 54d), ("↕", "MouseWheel", 60d, 97d, 38d, 34d),
            ("→", "MouseForward", 11d, 110d, 39d, 33d), ("←", "MouseBack", 11d, 146d, 39d, 33d)
        })
        {
            var button = EditorTheme.Button(glyph); button.Tag = name;
            Avalonia.Automation.AutomationProperties.SetName(button, PositionLabel(name)); ToolTip.SetTip(button, PositionLabel(name));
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
            if (!settings.ResetShortcuts())
            {
                Status("Could not save shortcut settings.");
                return;
            }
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
        panel.KeyUp += (_, e) =>
        {
            if (!testing) return;
            e.Handled = true;
            ObserveModifiers(e.KeyModifiers);
            if (!mouseSelected && selectedKey == KeyboardProfiles.Position(e)) selectedKey = null;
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
            var name = EditorShortcuts.MouseButton(e.GetCurrentPoint(panel).Properties.PointerUpdateKind);
            if (name is null) return;
            e.Handled = true;
            ObserveMouse(name, e.KeyModifiers);
        }, RoutingStrategies.Tunnel);
        panel.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!testing || !mouseSelected) return;
            ObserveModifiers(e.KeyModifiers);
            selectedKey = null;
            mouseSelected = false;
            e.Handled = true;
            Refresh();
        }, RoutingStrategies.Tunnel);
        panel.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!testing) return;
            e.Handled = true;
            if (e.Delta.Y != 0) ObserveMouse(e.Delta.Y > 0 ? "WheelUp" : "WheelDown", e.KeyModifiers);
        }, RoutingStrategies.Tunnel);
        if (settings.KeyboardLayout == KeyboardProfiles.Auto)
        {
            WatchKeyboardLayout(panel, () =>
            {
                var next = KeyboardProfiles.Current().Profile;
                if (next == profile) return;
                profile = next;
                DrawKeyboard();
                Refresh();
            });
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
