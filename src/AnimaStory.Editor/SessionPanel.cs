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
    private readonly TextBlock count = EditorTheme.Title("", 9);
    private readonly Border countBadge;
    private readonly TextBlock overview = EditorTheme.Label("");
    private ProjectSession? session;
    private IReadOnlyList<ParticipantRow> displayed = [];

    public SessionPanel(bool compact)
    {
        history = new ListBox
        {
            Background = Brushes.Transparent,
            MaxHeight = compact ? 286 : 380,
            ItemTemplate = new FuncDataTemplate<ProjectAction>((entry, _) => entry is null ? null : BuildAction(entry))
        };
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
        var activity = new StackPanel
        {
            Margin = new Thickness(0, 13, 0, 3),
            Spacing = 6,
            Children =
            {
                emptyHistory,
                history
            }
        };
        Content = EditorTheme.DialogTabs(("People", EditorTheme.DialogScroll(presence)), ("History", activity));
        var icon = new PathIcon { Width = 18, Height = 18, Data = Geometry.Parse("M 6,3 A 3,3 0 1 1 6,9 A 3,3 0 0 1 6,3 Z M 13,4 A 2.5,2.5 0 1 1 13,9 A 2.5,2.5 0 0 1 13,4 Z M 0,16 V 14 C 0,11 3,10 6,10 C 9,10 12,11 12,14 V 16 Z M 13,16 V 14 C 13,12.5 12.5,11.3 11.6,10.5 C 14.5,10.2 18,11.4 18,14 V 16 Z") };
        count.Foreground = EditorTheme.OnAccent;
        count.HorizontalAlignment = HorizontalAlignment.Center;
        countBadge = new Border { Background = EditorTheme.Accent, Width = 15, Height = 15, CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, -3, -3, 0), Child = count };
        Button = EditorTheme.Circle("Session", new Grid { Width = 28, Height = 28, Children = { icon, countBadge } });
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
        var rows = active.Select(person => new ParticipantRow(person.Name, person.Device, person.Activity, true, person.IsLocal))
            .Concat(offline.Select(member => new ParticipantRow(member.Name, member.Device, null, false, member.Id == session?.LocalActor.Id))).ToArray();
        overview.Text = rows.Length == 0 ? "Participants" : $"Participants · {active.Count} connected";
        countBadge.IsVisible = active.Count > 0;
        count.Text = active.Count > 9 ? "9+" : active.Count.ToString();
        Avalonia.Automation.AutomationProperties.SetHelpText(Button, $"{active.Count} connected");
        if (force || !displayed.SequenceEqual(rows))
        {
            displayed = rows;
            people.Children.Clear();
            if (rows.Length == 0) people.Children.Add(EditorTheme.Label("No participants yet"));
            foreach (var person in rows)
            {
                var name = EditorTheme.Title(person.Name + (person.IsLocal ? " · you" : ""), 13);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var context = person.Name == person.Device && person.Activity is not null ? person.Activity :
                    person.Device + (person.Activity is null ? "" : " · " + person.Activity);
                var activity = EditorTheme.Label(context, 11);
                activity.TextTrimming = TextTrimming.CharacterEllipsis;
                var connection = EditorTheme.Label(person.Connected ? "Connected" : "Disconnected", 11);
                if (person.Connected) connection.Foreground = EditorTheme.Accent;
                var entry = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 9 };
                Grid.SetColumn(connection, 1);
                entry.Children.Add(new StackPanel { Spacing = 2, Children = { name, activity } });
                entry.Children.Add(connection);
                people.Children.Add(new Border { Padding = new Thickness(1, 6), Child = entry });
            }
        }
        var entries = session?.Actions;
        if (!ReferenceEquals(entries, history.ItemsSource)) history.ItemsSource = entries;
        emptyHistory.IsVisible = entries is not { Count: > 0 };
        history.IsVisible = !emptyHistory.IsVisible;
    }

    private sealed record ParticipantRow(string Name, string Device, string? Activity, bool Connected, bool IsLocal);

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
