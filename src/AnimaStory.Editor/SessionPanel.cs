using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AnimaStory;

internal sealed class SessionPanel
{
    private readonly StackPanel people = new() { Spacing = 6 };
    private readonly ListBox history;
    private readonly TextBlock emptyHistory = EditorTheme.Label("No project actions yet");
    private ProjectSession? session;
    private IReadOnlyList<ProjectParticipant> displayed = [];

    public SessionPanel(bool compact)
    {
        history = new ListBox
        {
            Background = Brushes.Transparent,
            MaxHeight = compact ? 286 : 380,
            ItemTemplate = new FuncDataTemplate<ProjectAction>((entry, _) => entry is null ? null : BuildAction(entry))
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(history, ScrollBarVisibility.Disabled);
        var content = new StackPanel
        {
            Width = compact ? 270 : 360,
            Spacing = 9,
            Children =
            {
                EditorTheme.Title("Participants"),
                new ScrollViewer { MaxHeight = 143, Content = people },
                new Separator { Margin = new Thickness(0, 3) },
                EditorTheme.Title("Project history"),
                emptyHistory,
                history
            }
        };
        Button = EditorTheme.Button("Session");
        var flyout = new Flyout { Content = content, Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.FlyoutPresenterClasses.Add("editor-popup");
        Button.Flyout = flyout;
        SetSession(null);
    }

    public Button Button { get; }

    public void SetSession(ProjectSession? next)
    {
        if (session is not null) session.Changed -= OnSessionChanged;
        session = next;
        if (next is not null) next.Changed += OnSessionChanged;
        Refresh(force: true);
    }

    public void SetConnected(bool connected) { IsConnected = connected; Refresh(force: false); }

    private bool IsConnected { get; set; }
    private void OnSessionChanged() => Dispatcher.UIThread.Post(() => Refresh(force: false));

    private void Refresh(bool force)
    {
        var active = IsConnected ? session?.Participants ?? [] : [];
        Button.Content = active.Count > 0 ? $"Session · {active.Count}" : "Session";
        if (force || !displayed.SequenceEqual(active))
        {
            displayed = active;
            people.Children.Clear();
            if (active.Count == 0) people.Children.Add(EditorTheme.Label("No active server session"));
            foreach (var person in active)
            {
                var name = EditorTheme.Title(person.Name + (person.IsLocal ? " · you" : ""), 13);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var context = person.Name == person.Device && person.Activity is not null ? person.Activity :
                    person.Device + (person.Activity is null ? "" : " · " + person.Activity);
                var activity = EditorTheme.Label(context, 11);
                activity.TextTrimming = TextTrimming.CharacterEllipsis;
                var entry = new DockPanel { LastChildFill = true };
                var dot = new Border { Width = 7, Height = 7, Background = EditorTheme.Accent, CornerRadius = new CornerRadius(4),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
                DockPanel.SetDock(dot, Dock.Left);
                entry.Children.Add(dot);
                entry.Children.Add(new StackPanel { Children = { name, activity } });
                people.Children.Add(entry);
            }
        }
        var entries = session?.Actions;
        if (!ReferenceEquals(entries, history.ItemsSource)) history.ItemsSource = entries;
        emptyHistory.IsVisible = entries is not { Count: > 0 };
        history.IsVisible = !emptyHistory.IsVisible;
    }

    private static Control BuildAction(ProjectAction entry)
    {
        var title = EditorTheme.Title(entry.Action, 13);
        var detail = EditorTheme.Label(entry.Detail ?? "", 12);
        detail.TextWrapping = TextWrapping.Wrap;
        detail.IsVisible = entry.Detail is not null;
        var who = entry.Actor.Name == entry.Actor.Device ? entry.Actor.Name : $"{entry.Actor.Name} · {entry.Actor.Device}";
        var when = EditorTheme.Label($"{who} · {entry.Time.ToLocalTime():g}", 11);
        when.TextWrapping = TextWrapping.Wrap;
        return new StackPanel { Spacing = 3, Margin = new Thickness(0, 4), Children = { title, detail, when } };
    }
}
