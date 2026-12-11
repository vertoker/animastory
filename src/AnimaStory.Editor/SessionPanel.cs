using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Styling;

namespace AnimaStory;

internal sealed class SessionPanel
{
    private readonly StackPanel people = new() { Spacing = 6 };
    private readonly ListBox history;
    private readonly TextBlock emptyHistory = EditorTheme.Label("No project actions yet");
    private readonly TextBlock count = EditorTheme.Title("", 9);
    private readonly Border countBadge;
    private readonly TextBlock overview = EditorTheme.Label("");
    private ProjectSession? session;
    private IReadOnlyList<ParticipantRow> displayed = [];
    private IReadOnlyList<ProjectAction>? displayedActions;

    public SessionPanel(bool compact)
    {
        history = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<HistoryGraph.Row>((entry, _) => entry is null ? null : BuildAction(entry, compact))
        };
        history.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MinHeightProperty, 0d) }
        });
        ScrollViewer.SetHorizontalScrollBarVisibility(history, ScrollBarVisibility.Disabled);
        var presence = new StackPanel
        {
            Margin = new Thickness(0, 13, 0, 3),
            Spacing = 8,
            Children =
            {
                overview,
                people
            }
        };
        var activity = new Grid
        {
            Margin = new Thickness(0, 8, 0, 0),
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children =
            {
                emptyHistory,
                history
            }
        };
        Grid.SetRow(history, 1);
        Content = EditorTheme.DialogTabs(("People", EditorTheme.DialogScroll(presence)), ("History", activity));
        var icon = new PathIcon { Width = 18, Height = 18, Data = Geometry.Parse("M 6,3 A 3,3 0 1 1 6,9 A 3,3 0 0 1 6,3 Z M 13,4 A 2.5,2.5 0 1 1 13,9 A 2.5,2.5 0 0 1 13,4 Z M 0,16 V 14 C 0,11 3,10 6,10 C 9,10 12,11 12,14 V 16 Z M 13,16 V 14 C 13,12.5 12.5,11.3 11.6,10.5 C 14.5,10.2 18,11.4 18,14 V 16 Z") };
        count.Foreground = EditorTheme.OnAccent;
        count.HorizontalAlignment = HorizontalAlignment.Center;
        countBadge = new Border { Background = EditorTheme.Accent, Width = 15, Height = 15, CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, -3, -3, 0), Child = count };
        Button = WorkspaceToolbar.DockButton("Session", new Grid { Width = 24, Height = 24, Children = { icon, countBadge } }, !compact);
        SetSession(null);
    }

    public Button Button { get; }
    public Control Content { get; }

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
        var offline = (session?.KnownParticipants ?? []).Where(member => !active.Any(person => person.ProfileId == member.Id));
        var rows = active.Select(person => new ParticipantRow(person.ProfileId, person.Name, person.Device, person.Activity, true, person.IsLocal))
            .Concat(offline.Select(member => new ParticipantRow(member.Id, member.Name, member.Device, null, false, member.Id == session?.LocalActor.Id))).ToArray();
        overview.Text = rows.Length == 0 ? "Participants" : $"Participants · {active.Count} connected";
        countBadge.IsVisible = active.Count > 0;
        count.Text = active.Count > 9 ? "9+" : active.Count.ToString();
        ToolTip.SetTip(Button, $"{active.Count} connected");
        if (force || !displayed.SequenceEqual(rows))
        {
            displayed = rows;
            people.Children.Clear();
            if (rows.Length == 0) people.Children.Add(EditorTheme.Label("No participants yet"));
            foreach (var person in rows)
            {
                var name = EditorTheme.Title(person.Name + (person.IsLocal ? " · you" : ""), 13);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var matchingDevices = rows.Count(candidate => candidate.Name == person.Name && candidate.Device == person.Device);
                var device = person.IsLocal ? "This device" : matchingDevices > 1
                    ? $"{person.Device} · {person.DeviceId[^Math.Min(6, person.DeviceId.Length)..]}"
                    : person.Device;
                var context = EditorTheme.Label(device + (person.Activity is null ? "" : " · " + person.Activity), 11);
                context.TextTrimming = TextTrimming.CharacterEllipsis;
                var activity = EditorTheme.Label(person.Connected ? "Connected" : "Disconnected", 11);
                activity.TextTrimming = TextTrimming.CharacterEllipsis;
                if (person.Connected) activity.Foreground = EditorTheme.Accent;
                var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
                    Background = person.Connected ? EditorTheme.Accent : EditorTheme.Muted };
                var presence = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { dot, activity } };
                var entry = EditorTheme.Card(new StackPanel { Spacing = 3, Children = { name, context, presence } },
                    new Thickness(10, 7), radius: 8);
                entry.Background = EditorTheme.Lane;
                people.Children.Add(entry);
            }
        }
        var entries = session?.Actions;
        if (!ReferenceEquals(entries, displayedActions))
        {
            displayedActions = entries;
            history.ItemsSource = entries is null ? null : HistoryGraph.Build(entries);
        }
        emptyHistory.IsVisible = entries is not { Count: > 0 };
        history.IsVisible = !emptyHistory.IsVisible;
    }

    private sealed record ParticipantRow(string DeviceId, string Name, string Device, string? Activity, bool Connected, bool IsLocal);

    private static Control BuildAction(HistoryGraph.Row row, bool compact)
    {
        var entry = row.Action;
        var title = EditorTheme.Title(entry.Action, 12);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var who = entry.Actor.Name == entry.Actor.Device ? entry.Actor.Name : $"{entry.Actor.Name} · {entry.Actor.Device}";
        var author = EditorTheme.Label(who, 10);
        author.TextTrimming = TextTrimming.CharacterEllipsis;
        var when = EditorTheme.Label(entry.Time.ToLocalTime().ToString("HH:mm"), 10);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, author } };
        var grid = new Grid { Height = 34, ColumnSpacing = 6, Margin = new Thickness(0, 0, compact ? 12 : 0, 0),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Children = { new HistoryGraphCell(row), copy, when } };
        Grid.SetColumn(copy, 1);
        Grid.SetColumn(when, 2);
        ToolTip.SetTip(grid, $"{entry.Action}\n{entry.Detail}\n{who} · {entry.Time.ToLocalTime():g}");
        return grid;
    }
}
