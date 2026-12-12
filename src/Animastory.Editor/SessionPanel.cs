using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Styling;

namespace Animastory;

internal sealed class SessionPanel
{
    private readonly StackPanel devices = new() { Spacing = 4 };
    private readonly StackPanel info = new() { Spacing = 13 };
    private readonly ListBox history;
    private readonly TextBlock emptyHistory = EditorStrings.Label("No project actions yet");
    private readonly TextBlock count = EditorTheme.Title("", 9);
    private readonly Border countBadge;
    private readonly TextBlock overview = EditorTheme.Label("");
    private ProjectSession? session;
    private IReadOnlyList<ParticipantRow> displayed = [];
    private IReadOnlyList<ProjectAction>? displayedActions;
    private string? projectId;
    private string? projectName;
    private Uri? server;
    private string? location;

    public SessionPanel(bool compact)
    {
        history = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<HistoryGraph.Row>((entry, _) => entry is null ? null : BuildAction(entry))
        };
        history.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MinHeightProperty, 0d) }
        });
        ScrollViewer.SetHorizontalScrollBarVisibility(history, ScrollBarVisibility.Disabled);
        var presence = new StackPanel
        {
            Margin = new Thickness(0, 2, 0, 3),
            Spacing = 6,
            Children =
            {
                overview,
                devices
            }
        };
        var activity = new Grid
        {
            Margin = new Thickness(0, 2, 0, 0),
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children =
            {
                emptyHistory,
                history
            }
        };
        Grid.SetRow(history, 1);
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 3 };
        var body = new ContentControl();
        RenderTabs(tabs, body, ("Devices", EditorTheme.DialogScroll(presence)),
            ("History", activity), ("Info", EditorTheme.DialogScroll(info)));
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6, Children = { tabs, body } };
        Grid.SetRow(body, 1);
        Content = panel;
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

    public void SetConnected(bool connected)
    {
        if (IsConnected == connected) return;
        IsConnected = connected;
        Refresh(force: true);
        BuildInfo();
    }

    public void SetContext(string? id, string? name, Uri? endpoint, string? folder)
    {
        if ((projectId, projectName, server, location) == (id, name, endpoint, folder)) return;
        (projectId, projectName, server, location) = (id, name, endpoint, folder);
        Refresh(force: true);
        BuildInfo();
    }

    public void Localize()
    {
        displayedActions = null;
        Refresh(force: true);
        BuildInfo();
    }

    private bool IsConnected { get; set; }
    private void OnSessionChanged() => Dispatcher.UIThread.Post(() => Refresh(force: false));

    private void Refresh(bool force)
    {
        var local = session?.LocalActor;
        var active = IsConnected ? (session?.Participants ?? []).Where(p => p.ProfileId != local?.Id).ToArray() : [];
        var remote = (session?.KnownParticipants ?? []).Where(member => member.Id != local?.Id &&
            !active.Any(person => person.ProfileId == member.Id));
        var rows = new List<ParticipantRow>();
        if (local is not null) rows.Add(new ParticipantRow(local.Id, local.Name, local.Device, null, IsConnected, true));
        rows.AddRange(active.Select(person => new ParticipantRow(person.ProfileId, person.Name, person.Device, person.Activity, true, false)));
        rows.AddRange(remote.Select(member => new ParticipantRow(member.Id, member.Name, member.Device, null, false, false)));
        var connectedCount = active.Length + (IsConnected && local is not null ? 1 : 0);
        overview.Text = server is null ? EditorStrings.Get("Local project") : EditorStrings.Format("{0} connected", connectedCount);
        countBadge.IsVisible = connectedCount > 0;
        count.Text = connectedCount > 9 ? "9+" : connectedCount.ToString(EditorStrings.Culture);
        if (force || !displayed.SequenceEqual(rows))
        {
            displayed = rows;
            devices.Children.Clear();
            if (server is not null)
                AddDevice(EditorStrings.Get("Server"), server.Authority,
                    EditorStrings.Get(IsConnected ? "Connected" : "Offline"), IsConnected);
            if (rows.Count == 0) devices.Children.Add(EditorStrings.Label("No devices yet"));
            foreach (var person in rows)
            {
                var name = person.Name + (person.IsLocal ? " · " + EditorStrings.Get("You") : "");
                var shortId = person.DeviceId[^Math.Min(8, person.DeviceId.Length)..];
                var context = $"{person.Device} · {shortId}";
                if (!string.IsNullOrEmpty(person.Activity)) context += " · " + EditorStrings.Get(person.Activity);
                var activity = EditorStrings.Get(person.IsLocal ? "This device" : person.Connected ? "Connected" : "Offline");
                AddDevice(name, context, activity, person.Connected || person.IsLocal,
                    EditorStrings.Format("Full device ID: {0}", person.DeviceId));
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

    private void AddDevice(string name, string detail, string status, bool active, string? tooltip = null)
    {
        var heading = EditorTheme.Title(name, 13);
        var subtitle = EditorTheme.Label(detail, 11);
        heading.TextTrimming = subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        var state = EditorTheme.Label(status, 10);
        state.TextWrapping = TextWrapping.Wrap;
        state.MaxWidth = 100;
        state.Foreground = active ? EditorTheme.Accent : EditorTheme.Muted;
        var entry = new Grid { ColumnSpacing = 8, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children =
            { new StackPanel { Spacing = 3, Children = { heading, subtitle } }, state } };
        Grid.SetColumn(state, 1);
        var card = EditorTheme.Card(entry, new Thickness(9, 7), 5);
        card.Background = EditorTheme.Lane;
        ToolTip.SetTip(card, tooltip ?? detail);
        devices.Children.Add(card);
    }

    private void BuildInfo()
    {
        info.Children.Clear();
        Add("Project", projectName ?? projectId ?? EditorStrings.Get("No project open"));
        if (projectId is not null) Add("Project ID", projectId);
        Add("Project storage", location ?? EditorStrings.Get("Stored on this device"));
        Add("Server", server?.Authority ?? EditorStrings.Get("No server configured"));
        void Add(string label, string value)
        {
            var title = EditorStrings.Title(label, 12);
            var description = EditorTheme.Label(value, 12);
            description.TextWrapping = TextWrapping.Wrap;
            info.Children.Add(new StackPanel { Spacing = 3, Children = { title, description } });
        }
    }

    private static void RenderTabs(Grid rail, ContentControl body, params (string Label, Control Page)[] entries)
    {
        var tabs = new List<Button>();
        foreach (var (label, page) in entries)
        {
            var button = EditorStrings.Button(label, quiet: true);
            button.MinWidth = 0;
            button.MinHeight = 38;
            button.Padding = new Thickness(3);
            button.FontSize = 11;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Click += (_, _) => Select(button, page);
            Grid.SetColumn(button, tabs.Count);
            rail.Children.Add(button);
            tabs.Add(button);
        }
        Select(tabs[0], entries[0].Page);
        void Select(Button selected, Control page)
        {
            body.Content = page;
            foreach (var button in tabs) WorkspaceToolbar.SetActive(button, button == selected);
        }
    }

    private sealed record ParticipantRow(string DeviceId, string Name, string Device, string? Activity, bool Connected, bool IsLocal);

    private static Control BuildAction(HistoryGraph.Row row)
    {
        var entry = row.Action;
        var title = EditorTheme.Title(EditorStrings.Get(entry.Action), 12);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var who = entry.Actor.Name == entry.Actor.Device ? entry.Actor.Name : $"{entry.Actor.Name} · {entry.Actor.Device}";
        var author = EditorTheme.Label(who, 10);
        author.TextTrimming = TextTrimming.CharacterEllipsis;
        var when = EditorTheme.Label(entry.Time.ToLocalTime().ToString("t", EditorStrings.Culture), 10);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, author } };
        var grid = new Grid { Height = 31, ColumnSpacing = 6, Margin = new Thickness(0, 0, 14, 0),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Children = { new HistoryGraphCell(row), copy, when } };
        Grid.SetColumn(copy, 1);
        Grid.SetColumn(when, 2);
        ToolTip.SetTip(grid, $"{EditorStrings.Get(entry.Action)}\n{entry.Detail}\n{who} · {entry.Time.ToLocalTime().ToString("g", EditorStrings.Culture)}");
        return grid;
    }
}
