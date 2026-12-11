using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using Bit.Bcrdt;
using System.Text.Json;

namespace AnimaStory;

public sealed class EditorView : UserControl
{
    private static readonly string WorkspaceRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "workspaces");
    private static readonly string ProfileFile = Path.Combine(Path.GetDirectoryName(WorkspaceRoot)!, "profile.json");
    private readonly TextBox address = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5087", PlaceholderText = "Server address", MinWidth = 210 };
    private readonly TextBox projectId = new() { Text = ReadLastWorkspace(), PlaceholderText = "Project ID", MinWidth = 100 };
    private readonly TextBox token = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN"), PasswordChar = '●', PlaceholderText = "Access token", MinWidth = 140 };
    private readonly Button connect = EditorTheme.Button("Link server", primary: true);
    private readonly Button openLocal = EditorTheme.Button("Open local");
    private readonly TextBlock status = EditorTheme.Label("Opening workspace…");
    private readonly TextBlock projectTitle = EditorTheme.Title("AnimaStory", 17);
    private readonly TextBox displayName = new() { MaxLength = 60 };
    private readonly TextEditor script = new() { WordWrap = true, FontSize = 17, Padding = new Thickness(18), IsReadOnly = true };
    private readonly ComboBox mode = new() { ItemsSource = new[] { "Source", "Live Preview", "Reading" }, SelectedIndex = 1 };
    private readonly TextBox clipName = new() { PlaceholderText = "Clip name", MaxLength = 200 };
    private readonly Button attach = EditorTheme.Button("Link selection");
    private readonly ListBox clipList = new() { Background = Brushes.Transparent };
    private TabControl? workspaceTabs;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MarkdownView markdown;
    private BcrdtTextInputBinding? binding;
    private ProjectConnection? connection;
    private IReadOnlyList<ClipLink> clips = [];
    private bool rendering;
    private bool switching;
    private string? currentId;
    private readonly Flyout connectionForm;
    private readonly SessionPanel sessionPanel;
    private readonly TimelineEditor timeline;
    private ProjectActor actor = ReadActor();
    private DateTimeOffset previousScriptInput;
    private DateTimeOffset previousScriptAction;

    public EditorView(IMediaBackend mediaBackend, bool compact = false)
    {
        if (compact) address.Text = "https://animastory.vertoker.net";
        timeline = new TimelineEditor(mediaBackend, compact);
        sessionPanel = new SessionPanel(compact);
        Background = EditorTheme.Canvas;
        displayName.Text = actor.Name;
        status.TextWrapping = TextWrapping.Wrap;
        projectTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        markdown = new MarkdownView(script.TextArea.TextView);
        var project = EditorTheme.Button("Project");
        connectionForm = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = new StackPanel
            {
                Width = compact ? 270 : 334,
                Spacing = 7,
                Children =
                {
                    EditorTheme.Title("Project"), EditorTheme.Label("Project ID"), projectId, openLocal,
                    new Separator { Margin = new Thickness(0, 3) },
                    EditorTheme.Title("Server session"), EditorTheme.Label("Display name"), displayName,
                    EditorTheme.Label("Server address"), address, EditorTheme.Label("Access token"), token, connect
                }
            }
        };
        connectionForm.FlyoutPresenterClasses.Add("editor-popup");
        project.Flyout = connectionForm;
        Avalonia.Automation.AutomationProperties.SetName(script, "Script");
        Avalonia.Automation.AutomationProperties.SetName(displayName, "Display name");
        var headerRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 7,
            Margin = compact ? new Thickness(14, 8) : new Thickness(16, 10)
        };
        Place(headerRow, new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { projectTitle, status } }, 0);
        Place(headerRow, sessionPanel.Button, 1);
        Place(headerRow, project, 2);
        var header = new Border { Background = EditorTheme.Panel, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(0, 0, 0, 1), Child = headerRow };

        var editorPanel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        mode.HorizontalAlignment = HorizontalAlignment.Right;
        editorPanel.Children.Add(mode);
        var scriptSurface = EditorTheme.Card(script);
        Grid.SetRow(scriptSurface, 1);
        editorPanel.Children.Add(scriptSurface);
        var linkBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Place(linkBar, clipName, 0);
        Place(linkBar, attach, 1);
        Grid.SetRow(linkBar, 2);
        editorPanel.Children.Add(linkBar);

        var media = new Grid { RowDefinitions = new RowDefinitions("3*,2*"), RowSpacing = 10 };
        media.Children.Add(timeline.Library);
        var scriptLinks = Panel("Script links", clipList);
        Grid.SetRow(scriptLinks, 1);
        media.Children.Add(scriptLinks);
        Control body;
        if (compact)
        {
            var edit = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 10 };
            edit.Children.Add(timeline.Preview);
            Grid.SetRow(timeline.Tracks, 1);
            edit.Children.Add(timeline.Tracks);
            workspaceTabs = new TabControl
            {
                TabStripPlacement = Dock.Top,
                SelectedIndex = 0,
                ItemsSource = new[]
                {
                    WorkspaceTab("Script", editorPanel), WorkspaceTab("Media", media), WorkspaceTab("Edit", edit)
                }
            };
            timeline.SetVisible(false);
            body = workspaceTabs;
        }
        else
        {
            workspaceTabs = new TabControl
            {
                ItemsSource = new[]
                {
                    WorkspaceTab("Script", editorPanel), WorkspaceTab("Media", media)
                }
            };
            var desktop = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("2*,3*"),
                RowDefinitions = new RowDefinitions("*,Auto"),
                ColumnSpacing = 14,
                RowSpacing = 12
            };
            Place(desktop, workspaceTabs, 0);
            Place(desktop, timeline.Preview, 1);
            Grid.SetRow(timeline.Tracks, 1);
            Grid.SetColumnSpan(timeline.Tracks, 2);
            desktop.Children.Add(timeline.Tracks);
            body = desktop;
        }
        body.Margin = compact ? new Thickness(12, 4, 12, 10) : new Thickness(14, 10, 14, 12);

        var root = new DockPanel { Children = { header, body } };
        DockPanel.SetDock(header, Dock.Top);
        Content = root;

        connect.Click += async (_, _) => await OpenWorkspaceAsync(linkServer: true);
        openLocal.Click += async (_, _) => await OpenWorkspaceAsync(linkServer: false);
        displayName.LostFocus += async (_, _) => await UpdateActorAsync();
        workspaceTabs.SelectionChanged += async (_, change) =>
        {
            if (!ReferenceEquals(change.Source, workspaceTabs)) return;
            if (compact) timeline.SetVisible(workspaceTabs.SelectedIndex == 2);
            await PublishActivityAsync();
        };
        timeline.Activated += async () => await PublishActivityAsync("Timeline");
        script.GotFocus += async (_, _) => await PublishActivityAsync("Script");
        attach.Click += Attach;
        clipName.TextChanged += (_, _) => RefreshActions();
        clipList.SelectionChanged += JumpToClip;
        mode.SelectionChanged += (_, _) => RefreshPreview();
        script.TextChanged += ScriptChanged;
        script.TextArea.SelectionChanged += (_, _) => TrackSelection();
        script.TextArea.Caret.PositionChanged += (_, _) =>
        {
            TrackSelection();
            var line = script.TextArea.Caret.Line;
            if (markdown.ActiveLine == line) return;
            markdown.ActiveLine = line;
            script.TextArea.TextView.Redraw();
        };
        DetachedFromVisualTree += OnClosed;
        Loaded += async (_, _) => await OpenWorkspaceAsync(linkServer: false);
        RefreshPreview();
    }

    private static TabItem WorkspaceTab(string name, Control content) => new()
    {
        Header = EditorTheme.Title(name, 14),
        Content = content,
        Padding = new Thickness(12, 8),
        MinHeight = 42
    };

    private static Control Panel(string title, ListBox list)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        grid.Children.Add(EditorTheme.Title(title));
        Grid.SetRow(list, 1);
        grid.Children.Add(list);
        return EditorTheme.Card(grid, new Thickness(10));
    }

    private static ListBoxItem CreateClipItem(ClipLink clip) => new()
    {
        Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = clip.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = clip.Start is null ? "Text removed · " + clip.Quote : clip.Quote,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap
                }
            }
        }
    };

    private static void Place(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private async Task OpenWorkspaceAsync(bool linkServer)
    {
        if (switching || lifetime.IsCancellationRequested) return;
        var id = projectId.Text?.Trim() ?? "";
        try { ProjectConnection.ValidateProjectId(id); }
        catch (ArgumentException error) { status.Text = error.Message; return; }
        if (!linkServer && connection?.Shared.Sync is null && currentId == id) return;
        var previousId = currentId;
        var serverAddress = address.Text ?? "";
        var accessToken = token.Text ?? "";
        switching = true;
        openLocal.IsEnabled = connect.IsEnabled = false;
        status.Text = linkServer ? "Linking workspace…" : "Opening workspace…";
        script.IsReadOnly = true;
        RefreshActions();
        var directory = Path.Combine(WorkspaceRoot, id);
        try
        {
            await ReleaseReplicaAsync();
            var replica = linkServer
                ? await ProjectConnection.OpenAsync(serverAddress, id, accessToken, lifetime.Token, workspaceDirectory: directory)
                : await ProjectConnection.OpenLocalAsync(id, directory, lifetime.Token);
            await UseReplicaAsync(replica, id);
            connectionForm.Hide();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (previousId is not null && !lifetime.IsCancellationRequested)
            {
                try
                {
                    var fallback = await ProjectConnection.OpenLocalAsync(previousId, Path.Combine(WorkspaceRoot, previousId), lifetime.Token);
                    await UseReplicaAsync(fallback, previousId);
                }
                catch (Exception fallback) { status.Text = exception.Message + " " + fallback.Message; return; }
            }
            status.Text = exception.Message;
        }
        finally
        {
            switching = false;
            openLocal.IsEnabled = connect.IsEnabled = true;
            RefreshPreview();
        }
    }

    private async Task UseReplicaAsync(ProjectConnection replica, string id)
    {
        if (lifetime.IsCancellationRequested)
        {
            await replica.DisposeAsync();
            return;
        }
        connection = replica;
        await UpdateActorAsync();
        sessionPanel.SetSession(replica.Session);
        await PublishActivityAsync();
        binding = new BcrdtTextInputBinding(replica.Shared.Text("script"), action => Dispatcher.UIThread.Post(action));
        binding.Changed += RefreshDocument;
        replica.Shared.Crdt.Updated += OnReplicaUpdated;
        if (replica.Shared.Sync is { } sync)
        {
            sync.StatusChanged += OnStatusChanged;
            sync.Synced += OnSynced;
        }
        rendering = true;
        script.Text = binding.Value;
        script.Document.UndoStack.ClearAll();
        rendering = false;
        timeline.SetWorkspace(replica.Timeline);
        currentId = id;
        projectTitle.Text = id;
        previousScriptInput = previousScriptAction = default;
        RememberWorkspace(id);
        RefreshDocument();
    }

    private static ProjectActor ReadActor()
    {
        try
        {
            if (File.Exists(ProfileFile) && JsonSerializer.Deserialize<ProjectActor>(File.ReadAllText(ProfileFile)) is { } saved)
                return saved with { Device = ProjectActor.PlatformName };
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        return ProjectActor.Default;
    }

    private async Task UpdateActorAsync()
    {
        if (connection is not { } current || lifetime.IsCancellationRequested) return;
        var name = displayName.Text?.Trim();
        if (!string.IsNullOrEmpty(name)) actor = actor with { Name = name };
        await current.Session.SetActorAsync(actor);
        try { File.WriteAllText(ProfileFile, JsonSerializer.Serialize(actor)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private async Task PublishActivityAsync(string? section = null)
    {
        if (connection is not { } current || lifetime.IsCancellationRequested) return;
        var activity = section ?? (workspaceTabs?.SelectedIndex switch { 1 => "Media", 2 => "Timeline", _ => "Script" });
        await current.Session.SetActivityAsync(activity);
    }

    private static string ReadLastWorkspace()
    {
        var configured = Environment.GetEnvironmentVariable("ANIMASTORY_PROJECT");
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        try
        {
            var file = Path.Combine(WorkspaceRoot, "last-workspace.txt");
            if (File.Exists(file))
            {
                var id = File.ReadAllText(file).Trim();
                ProjectConnection.ValidateProjectId(id);
                return id;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        return "demo";
    }

    private static void RememberWorkspace(string id)
    {
        // A failed preference write must not interrupt editing or saving the current project.
        try { File.WriteAllText(Path.Combine(WorkspaceRoot, "last-workspace.txt"), id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void OnReplicaUpdated(BcrdtUpdateEventArgs _) => Dispatcher.UIThread.Post(RefreshDocument);
    private void OnStatusChanged(BcrdtConnectionStatus _) => Dispatcher.UIThread.Post(RefreshStatus);
    private void OnSynced() => Dispatcher.UIThread.Post(RefreshStatus);

    private void RefreshDocument()
    {
        if (connection is null || binding is null) return;
        rendering = true;
        try
        {
            if (binding.HasPendingChanges)
            {
                var update = binding.CreateUpdate();
                if (script.Text == update.Expected)
                {
                    if (script.Text != update.Value)
                    {
                        script.Document.Replace(0, script.Document.TextLength, update.Value);
                        // Remote edits must not be replayed as local undo commands.
                        script.Document.UndoStack.ClearAll();
                    }
                    script.Select(update.SelectionStart, update.SelectionEnd - update.SelectionStart);
                    binding.Acknowledge(update);
                }
                else
                {
                    binding.Reject(update);
                }
            }

            var current = connection.Project.Clips();
            if (!clips.SequenceEqual(current))
            {
                clips = current;
                clipList.ItemsSource = clips.Select(CreateClipItem).ToArray();
            }
            RefreshPreview();
            RefreshStatus();
        }
        finally
        {
            rendering = false;
        }
    }

    private void RefreshStatus()
    {
        if (connection is null) return;
        var connected = connection.Shared.Sync is not null && connection.Shared.IsSynced;
        status.Text = connected ? "Synced" : connection.Shared.Sync is null ? "On this device" : "Offline · reconnecting";
        sessionPanel.SetConnected(connected);
        RefreshActions();
    }

    private void ScriptChanged(object? sender, EventArgs args)
    {
        if (rendering || binding is null || connection is not { } current) return;
        var before = binding.Value;
        binding.ApplyInput(script.Text, script.SelectionStart, script.SelectionStart + script.SelectionLength);
        if (!string.Equals(before, script.Text, StringComparison.Ordinal))
        {
            var now = DateTimeOffset.UtcNow;
            if (now - previousScriptInput > TimeSpan.FromSeconds(2) || now - previousScriptAction > TimeSpan.FromSeconds(12))
            {
                current.Session.Record("Edited script");
                previousScriptAction = now;
            }
            previousScriptInput = now;
        }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        markdown.Reading = mode.SelectedIndex == 2;
        markdown.Preview = mode.SelectedIndex != 0;
        script.IsReadOnly = binding is null || switching || markdown.Reading;
        markdown.Update(script.Text, clips);
        RefreshActions();
    }

    private void TrackSelection()
    {
        if (!rendering && binding is not null)
            binding.SetSelection(script.SelectionStart, script.SelectionStart + script.SelectionLength);
        RefreshActions();
    }

    private void RefreshActions() => attach.IsEnabled =
        connection is not null && !switching && !markdown.Reading && script.SelectionLength > 0 &&
        !string.IsNullOrWhiteSpace(clipName.Text);

    private void Attach(object? sender, RoutedEventArgs args)
    {
        if (connection is null || binding is null || script.SelectionLength == 0) return;
        var start = binding.ToDocumentIndex(script.SelectionStart);
        var end = binding.ToDocumentIndex(script.SelectionStart + script.SelectionLength);
        if (end <= start) return;
        connection.Project.Attach(start, end - start, clipName.Text ?? "");
        clipName.Clear();
        RefreshDocument();
    }

    private void JumpToClip(object? sender, SelectionChangedEventArgs args)
    {
        if (clipList.SelectedIndex < 0 || clipList.SelectedIndex >= clips.Count ||
            clips[clipList.SelectedIndex].Start is not int start) return;
        if (workspaceTabs is not null) workspaceTabs.SelectedIndex = 0;
        var clip = clips[clipList.SelectedIndex];
        if (start + clip.Length > script.Document.TextLength) return;
        script.Focus();
        script.Select(start, clip.Length);
        script.ScrollToLine(script.Document.GetLineByOffset(start).LineNumber);
    }

    private async void OnClosed(object? sender, EventArgs args) => await CloseProjectAsync();

    public void PauseMedia() => timeline.StopPlayback();

    public async Task CloseProjectAsync()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        timeline.Dispose();
        await ReleaseReplicaAsync();
        lifetime.Dispose();
    }

    private async Task ReleaseReplicaAsync()
    {
        if (binding is not null)
        {
            binding.Changed -= RefreshDocument;
            binding.Dispose();
            binding = null;
        }
        if (connection is { } closing)
        {
            connection = null;
            sessionPanel.SetSession(null);
            if (!lifetime.IsCancellationRequested) timeline.SetWorkspace(null);
            closing.Shared.Crdt.Updated -= OnReplicaUpdated;
            if (closing.Shared.Sync is { } sync)
            {
                sync.StatusChanged -= OnStatusChanged;
                sync.Synced -= OnSynced;
            }
            await closing.DisposeAsync();
        }
    }
}
