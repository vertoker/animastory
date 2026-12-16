using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

internal enum WorkspaceSection { Media, Script, Video, Export }

internal sealed class WorkspaceToolbar : Border
{
    private readonly Button[] navigation;
    private readonly WorkspaceSection[] sections;
    private readonly TextBlock initials = EditorTheme.Title("A", 12);
    private readonly Border signal = new()
    {
        Height = 6, Width = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom, Background = EditorTheme.Muted
    };
    private readonly TextBlock project = EditorTheme.Label("", 13);
    private readonly TextBlock dirty = new()
    {
        Text = "*", FontSize = 14, Foreground = Brush.Parse("#E3BC77"), IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, -6, -6, 0)
    };

    public WorkspaceToolbar(bool compact, Button session)
    {
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4,
            HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        EditorIcon[] glyphs = [EditorIcon.Media, EditorIcon.Script, compact ? EditorIcon.Video : EditorIcon.Export];
        sections = [WorkspaceSection.Media, WorkspaceSection.Script, compact ? WorkspaceSection.Video : WorkspaceSection.Export];
        navigation = sections.Select((section, index) =>
        {
            var tab = DockButton(section.ToString(), EditorIcons.Create(glyphs[index]), showLabel: true);
            tab.MinWidth = compact ? 42 : 86;
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            tab.Click += (_, _) => Selected?.Invoke(section);
            Grid.SetColumn(tab, index);
            tabs.Children.Add(tab);
            return tab;
        }).ToArray();

        initials.HorizontalAlignment = HorizontalAlignment.Center;
        var avatar = new Grid { Width = 22, Height = 22, Children = { initials, signal } };
        if (compact) avatar.Children.Add(dirty);
        Account = DockButton("Account", avatar);
        Inspector = DockButton("Inspector", EditorIcons.Create(EditorIcon.Inspector), !compact);
        Projects = DockButton("Projects", EditorIcons.Create(EditorIcon.Projects), !compact);
        Settings = DockButton("Settings", EditorIcons.Create(EditorIcon.Settings));
        Undo.Focusable = Redo.Focusable = false;
        UpdateHistory(false, false);
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { Inspector, session, Projects }
        };
        var bar = new Grid { ColumnSpacing = compact ? 3 : 12, ColumnDefinitions = new ColumnDefinitions(compact ? "Auto,*,Auto" : "*,Auto,*"),
            Margin = compact ? new Thickness(5, 5) : new Thickness(12, 6) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = compact ? 0 : 2, Children = { Account } };
        if (compact)
        {
            right.Children.Add(Settings);
            var more = DockButton("More workspace actions", EditorIcons.Create(EditorIcon.More));
            more.IsVisible = false;
            var profile = MenuAction("Account", Account);
            var people = MenuAction("Session", session);
            more.Flyout = new MenuFlyout { ItemsSource = new[] { profile, people, MenuAction("Projects", Projects), MenuAction("Settings", Settings) } };
            right.Children.Add(more);
            SizeChanged += (_, args) =>
            {
                var width = args.NewSize.Width;
                // Keep all editing controls reachable in one row. Move only
                // secondary destinations to the overflow menu on narrow phones.
                profile.IsVisible = !(Account.IsVisible = width >= 365);
                people.IsVisible = !(session.IsVisible = width >= 414);
                Projects.IsVisible = Settings.IsVisible = width >= 465;
                more.IsVisible = !Projects.IsVisible;
                bar.ColumnSpacing = tabs.ColumnSpacing = right.Spacing = width < 380 ? 0 : 2;
                Undo.MinWidth = Redo.MinWidth = width < 318 ? 38 : 44;
            };
        }
        if (!compact)
        {
            project.MaxWidth = 160;
            project.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(project);
            SizeChanged += (_, e) => project.MaxWidth = Math.Clamp((e.NewSize.Width - 314) / 2 - 146, 0, 160);
        }
        left.Children.Add(Undo);
        left.Children.Add(Redo);
        Grid.SetColumn(tabs, 1);
        Grid.SetColumn(right, 2);
        bar.Children.Add(left);
        bar.Children.Add(tabs);
        bar.Children.Add(right);
        Background = EditorTheme.Panel;
        BorderBrush = EditorTheme.Frame;
        BorderThickness = new Thickness(0, 1, 0, 0);
        Child = bar;
        SetSection(WorkspaceSection.Media);
    }

    public Button Account { get; }
    public Button Inspector { get; }
    public Button Projects { get; }
    public Button Settings { get; }
    public Button Undo { get; } = DockButton("Undo", EditorIcons.Create(EditorIcon.Undo));
    public Button Redo { get; } = DockButton("Redo", EditorIcons.Create(EditorIcon.Redo));
    public void UpdateHistory(bool canUndo, bool canRedo)
    {
        Undo.IsEnabled = canUndo;
        Redo.IsEnabled = canRedo;
    }
    public event Action<WorkspaceSection>? Selected;

    private static MenuItem MenuAction(string title, Button button)
    {
        var item = EditorStrings.Menu(title);
        item.Click += (_, _) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return item;
    }

    public void SetSection(WorkspaceSection selected)
    {
        for (var index = 0; index < navigation.Length; index++)
            SetActive(navigation[index], sections[index] == selected);
    }

    public static void SetActive(Button tab, bool active)
    {
        tab.Classes.Set("current", active);
        tab.Background = active ? EditorTheme.AccentSurface : Brushes.Transparent;
        tab.Foreground = active ? EditorTheme.Text : EditorTheme.Muted;
        tab.BorderBrush = active ? EditorTheme.Accent : Brushes.Transparent;
        AutomationProperties.SetHelpText(tab, active ? "Active" : "Inactive");
    }

    public static Button DockButton(string name, Control icon, bool showLabel = false)
    {
        var button = EditorStrings.IconButton(name, quiet: true);
        button.MinHeight = button.MinWidth = 44;
        button.Padding = new Thickness(3);
        button.BorderThickness = new Thickness(1);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        var label = EditorStrings.Label(name, 10);
        label.ClearValue(TextBlock.ForegroundProperty);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        button.Content = showLabel ? new StackPanel { Spacing = 3, Children = { icon, label } } : icon;
        SetActive(button, false);
        AutomationProperties.SetName(button, name);
        return button;
    }

    public static PathIcon Glyph(string geometry) => new() { Data = Geometry.Parse(geometry), Width = 17, Height = 17 };

    public string DirtyStatusText { get; private set; } = "";

    public void SetDirty(bool value, string description)
    {
        dirty.IsVisible = value;
        DirtyStatusText = description;
        ToolTip.SetTip(dirty, description);
    }

    public void SetAccount(string name, string? projectName, string state, bool connected, bool reconnecting)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        initials.Text = parts.Length == 0 ? "A" : string.Concat(parts.Take(2).Select(part => StringInfo.GetNextTextElement(part))).ToUpperInvariant();
        project.Text = projectName ?? EditorApp.ProductName;
        signal.Background = connected ? EditorTheme.Accent : reconnecting ? Brush.Parse("#F1C21B") : EditorTheme.Muted;
        ToolTip.SetTip(Account, $"{name} · {state}");
    }
}
