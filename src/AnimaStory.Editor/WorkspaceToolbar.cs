using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal enum WorkspaceSection { Media, Script, Video }

internal sealed class WorkspaceToolbar : Border
{
    private readonly Button[] navigation;
    private readonly TextBlock initials = EditorTheme.Title("A", 12);
    private readonly Border signal = new()
    {
        Height = 6, Width = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom, Background = EditorTheme.Muted
    };
    private readonly TextBlock project = EditorTheme.Label("", 13);

    public WorkspaceToolbar(bool compact, Button session)
    {
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4,
            HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        string[] glyphs =
        [
            "M2,3 H14 V13 H2 Z M4,5 V11 H12 V5 Z M5,6 H7 V8 H5 Z M4,11 L8,7 L12,11 Z",
            "M3,2 H13 V14 H3 Z M5,4 V12 H11 V4 Z M6,5 H10 V6 H6 Z M6,8 H10 V9 H6 Z",
            "M2,3 H14 V10 H2 Z M4,5 V8 H12 V5 Z M2,12 H8 V14 H2 Z M9,12 H14 V14 H9 Z"
        ];
        navigation = Enum.GetValues<WorkspaceSection>().Select(section =>
        {
            var tab = DockButton(section.ToString(), Glyph(glyphs[(int)section]), showLabel: true);
            tab.MinWidth = compact ? 42 : 86;
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            tab.Click += (_, _) => Selected?.Invoke(section);
            Grid.SetColumn(tab, (int)section);
            tabs.Children.Add(tab);
            return tab;
        }).ToArray();

        initials.HorizontalAlignment = HorizontalAlignment.Center;
        var avatar = new Grid { Width = 22, Height = 22, Children = { initials, signal } };
        Account = DockButton("Account", avatar);
        Inspector = DockButton("Inspector", Glyph("M2,3 H14 V13 H2 Z M4,5 V11 H8 V5 Z M10,5 V11 H12 V5 Z"), !compact);
        Projects = DockButton("Projects", Glyph("M2,4 H7 L8,6 H14 V13 H2 Z M4,8 V11 H12 V8 Z"), !compact);
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { Inspector, session, Projects }
        };
        var bar = new Grid { ColumnSpacing = compact ? 3 : 12, ColumnDefinitions = new ColumnDefinitions(compact ? "Auto,*,Auto" : "*,Auto,*"),
            Margin = compact ? new Thickness(5, 5) : new Thickness(12, 6) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Account } };
        if (!compact)
        {
            project.MaxWidth = 160;
            project.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(project);
        }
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
    public event Action<WorkspaceSection>? Selected;

    public void SetSection(WorkspaceSection selected)
    {
        for (var index = 0; index < navigation.Length; index++)
            SetActive(navigation[index], index == (int)selected);
    }

    public static void SetActive(Button tab, bool active)
    {
        tab.Background = active ? EditorTheme.AccentSurface : Brushes.Transparent;
        tab.Foreground = active ? EditorTheme.Accent : EditorTheme.Muted;
        tab.BorderBrush = active ? EditorTheme.Accent : Brushes.Transparent;
        AutomationProperties.SetHelpText(tab, active ? "Active" : "Inactive");
    }

    public static Button DockButton(string name, Control icon, bool showLabel = false)
    {
        var button = EditorTheme.Button(name);
        button.MinHeight = button.MinWidth = 44;
        button.Padding = new Thickness(3);
        button.BorderThickness = new Thickness(1);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Content = showLabel
            ? new StackPanel { Spacing = 3, Children = { icon, new TextBlock { Text = name, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center } } }
            : icon;
        SetActive(button, false);
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    public static PathIcon Glyph(string geometry) => new() { Data = Geometry.Parse(geometry), Width = 17, Height = 17 };

    public void SetAccount(string name, string? projectName, string state, bool connected, bool reconnecting)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        initials.Text = parts.Length == 0 ? "A" : string.Concat(parts.Take(2).Select(part => StringInfo.GetNextTextElement(part))).ToUpperInvariant();
        project.Text = projectName ?? "AnimaStory";
        signal.Background = connected ? EditorTheme.Accent : reconnecting ? Brush.Parse("#F1C21B") : EditorTheme.Muted;
        ToolTip.SetTip(Account, $"{name} · {state}");
    }
}
