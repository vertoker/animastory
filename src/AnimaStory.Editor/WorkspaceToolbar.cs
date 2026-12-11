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
    private readonly TextBlock initials = EditorTheme.Title("A", 13);
    private readonly Border signal = new() { Height = 8, Width = 8, CornerRadius = new CornerRadius(4),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 1, 1), Background = EditorTheme.Muted };
    private readonly TextBlock project = EditorTheme.Label("", 13);

    public WorkspaceToolbar(bool compact, Button session)
    {
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 3,
            VerticalAlignment = VerticalAlignment.Center };
        navigation = Enum.GetValues<WorkspaceSection>().Select(section =>
        {
            var tab = EditorTheme.Button(section.ToString());
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            tab.Padding = new Thickness(compact ? 6 : 16, 0);
            tab.MinHeight = 42;
            tab.CornerRadius = new CornerRadius(21);
            tab.FontSize = compact ? 13 : 14;
            tab.Click += (_, _) => Selected?.Invoke(section);
            Grid.SetColumn(tab, (int)section);
            tabs.Children.Add(tab);
            return tab;
        }).ToArray();

        initials.HorizontalAlignment = HorizontalAlignment.Center;
        var avatar = new Grid { Width = 28, Height = 28, Children = { initials, signal } };
        Account = EditorTheme.Circle("Account", avatar);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { Account, session } };
        var bar = new Grid { ColumnSpacing = 9, ColumnDefinitions = new ColumnDefinitions(compact ? "*,Auto" : "*,Auto,*"),
            Margin = compact ? new Thickness(10, 5) : new Thickness(15, 6) };
        if (!compact)
        {
            project.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(project);
            Grid.SetColumn(tabs, 1);
        }
        Grid.SetColumn(right, compact ? 1 : 2);
        var tabRail = new Border
        {
            Background = EditorTheme.Canvas,
            CornerRadius = new CornerRadius(25),
            Padding = new Thickness(3),
            Child = tabs
        };
        Grid.SetColumn(tabRail, compact ? 0 : 1);
        bar.Children.Add(tabRail);
        bar.Children.Add(right);
        Background = EditorTheme.Panel;
        BorderBrush = EditorTheme.Frame;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Child = bar;
        SetSection(WorkspaceSection.Media);
    }

    public Button Account { get; }
    public event Action<WorkspaceSection>? Selected;

    public void SetSection(WorkspaceSection selected)
    {
        for (var index = 0; index < navigation.Length; index++)
        {
            var active = index == (int)selected;
            var tab = navigation[index];
            tab.Background = active ? EditorTheme.AccentSurface : Brushes.Transparent;
            tab.Foreground = active ? EditorTheme.Accent : EditorTheme.Muted;
            tab.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
            AutomationProperties.SetHelpText(tab, active ? "Current workspace" : "Open workspace");
        }
    }

    public void SetAccount(string name, string? projectName, string state, bool connected, bool reconnecting)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        initials.Text = parts.Length == 0 ? "A" : string.Concat(parts.Take(2).Select(part => StringInfo.GetNextTextElement(part))).ToUpperInvariant();
        project.Text = projectName ?? "AnimaStory";
        signal.Background = connected ? EditorTheme.Accent : reconnecting ? Brush.Parse("#E3AC64") : EditorTheme.Muted;
        AutomationProperties.SetHelpText(Account, $"{name} · {state}");
        ToolTip.SetTip(Account, $"{name} · {state}");
    }
}
