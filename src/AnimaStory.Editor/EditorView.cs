using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using Bit.Bcrdt;
using System.Text.Json;

namespace AnimaStory;

public sealed partial class EditorView : UserControl
{
    private static readonly string WorkspaceRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "workspaces");
    private static readonly string ProfileFile = Path.Combine(Path.GetDirectoryName(WorkspaceRoot)!, "profile.json");
    private readonly TextBox address = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5087", PlaceholderText = "Server address", MinWidth = 210 };
    private readonly TextBox projectId = new() { PlaceholderText = "Project ID", MinWidth = 100 };
    private readonly TextBox token = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN"), PasswordChar = '●', PlaceholderText = "Access token", MinWidth = 140 };
    private readonly Button connect = EditorStrings.Button("Link server", primary: true);
    private readonly TextBlock status = EditorTheme.Label("");
    private readonly Button disconnect = EditorStrings.Button("Disconnect server");
    private readonly TextBox displayName = new() { MaxLength = 60 };
    private readonly TextEditor script = new() { WordWrap = true, FontSize = 17, Padding = new Thickness(18), IsReadOnly = true };
    private readonly ListBox clipList = new() { Background = Brushes.Transparent };
    private readonly CancellationTokenSource lifetime = new();
    private readonly MarkdownView markdown;
    private BcrdtTextInputBinding? binding;
    private ProjectConnection? connection;
    private IReadOnlyList<ClipLink> clips = [];
    private bool rendering;
    private bool switching;
    private string? currentId;
    private readonly WorkspaceToolbar toolbar;
    private readonly WorkspacePane pane;
    private readonly WorkspacePane? compactInspector;
    private readonly Control accountPanel;
    private readonly DockPanel workspaceRoot;
    private readonly ProjectsView projects;
    private readonly ContentControl workspaceContent = new();
    private readonly Control scriptPanel;
    private readonly Control mediaPanel;
    private readonly Control? videoPanel;
    private readonly Grid? desktop;
    private readonly GridSplitter? workspaceDivider;
    private GridLength sidebarWidth = new(315);
    private readonly bool compact;
    private WorkspaceSection section;
    private Button? panelButton;
    private readonly Grid editorLayers;
    private TopLevel? host;
    private readonly SessionPanel sessionPanel;
    private readonly TimelineEditor timeline;
    private ProjectActor actor = ReadActor();
    private DateTimeOffset previousScriptInput;
    private DateTimeOffset previousScriptAction;

    public EditorView(IMediaBackend mediaBackend, bool compact = false)
        : this(mediaBackend, AppSettings.Load(), compact) { }

    internal EditorView(IMediaBackend mediaBackend, AppSettings settings, bool compact = false)
    {
        this.settings = settings;
        this.compact = compact;
        if (compact) address.Text = "https://animastory.vertoker.net";
        timeline = new TimelineEditor(mediaBackend, compact);
        EditorStrings.Bind(address, TextBox.PlaceholderTextProperty, "Server address");
        EditorStrings.Bind(projectId, TextBox.PlaceholderTextProperty, "Project ID");
        EditorStrings.Bind(token, TextBox.PlaceholderTextProperty, "Access token");
        sessionPanel = new SessionPanel(compact);
        toolbar = new WorkspaceToolbar(compact, sessionPanel.Button);
        pane = new WorkspacePane(compact);
        projects = new ProjectsView(this, compact);
        Background = EditorTheme.Canvas;
        displayName.Text = actor.Name;
        status.TextWrapping = TextWrapping.Wrap;
        storageNotice.TextWrapping = TextWrapping.Wrap;
        var saveFolder = EditorStrings.Button("Save to folder");
        saveFolder.HorizontalAlignment = HorizontalAlignment.Left;
        markdown = new MarkdownView(script, compact);
        var profile = new StackPanel
        {
            Margin = new Thickness(0, 13, 0, 3),
            Spacing = 8,
            Children =
            {
                new StackPanel
                {
                    Spacing = 3, Margin = new Thickness(0, 0, 0, 6),
                    Children = { EditorTheme.Title(ProjectActor.PlatformName, 16), status }
                },
                EditorStrings.Label("Display name"), displayName,
                new Separator { Margin = new Thickness(0, 8, 0, 5) },
                EditorStrings.Title("Project storage", 14), storageNotice, saveFolder
            }
        };
        var server = new StackPanel
        {
            Margin = new Thickness(0, 13, 0, 3),
            Spacing = 8,
            Children = { EditorStrings.Label("Server address"), address, EditorStrings.Label("Access token"), token, connect, disconnect }
        };
        accountPanel = EditorTheme.DialogTabs(("Profile", EditorTheme.DialogScroll(profile)), ("Server", EditorTheme.DialogScroll(server)));
        disconnect.IsVisible = false;
        Avalonia.Automation.AutomationProperties.SetName(script, "Script");
        Avalonia.Automation.AutomationProperties.SetName(displayName, "Display name");

        scriptPanel = BuildScriptPanel();

        var media = new Grid { RowDefinitions = new RowDefinitions("4*,2*"), RowSpacing = 8 };
        media.Children.Add(timeline.Library);
        var scriptLinks = Panel("Script links", clipList);
        Grid.SetRow(scriptLinks, 1);
        media.Children.Add(scriptLinks);
        mediaPanel = media;
        Control body;
        if (compact)
        {
            var edit = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), RowSpacing = 7 };
            compactInspector = new WorkspacePane(compact: true, inline: true);
            compactInspector.Closed += ClosePane;
            timeline.ClipSelectionChanged += UpdateCompactInspectorTracks;
            edit.SizeChanged += (_, args) => compactInspector.MaxHeight = args.NewSize.Height * 0.53;
            edit.Children.Add(timeline.Preview);
            Grid.SetRow(timeline.Tracks, 2);
            Grid.SetRow(compactInspector, 1);
            edit.Children.Add(timeline.Tracks);
            edit.Children.Add(compactInspector);
            videoPanel = edit;
            body = workspaceContent;
        }
        else
        {
            desktop = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("315,6,*"),
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 6
            };
            desktop.ColumnDefinitions[0].MinWidth = 210;
            workspaceDivider = new GridSplitter { ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext, Classes = { "workspace-divider" },
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            workspaceDivider.DragStarted += (_, _) => workspaceDivider.Classes.Add("dragging");
            workspaceDivider.DragCompleted += (_, _) => workspaceDivider.Classes.Remove("dragging");
            Place(desktop, workspaceContent, 0);
            Place(desktop, workspaceDivider, 1);
            Place(desktop, timeline.Preview, 2);
            Grid.SetRow(timeline.Tracks, 1);
            Grid.SetColumnSpan(timeline.Tracks, 3);
            desktop.Children.Add(timeline.Tracks);
            body = desktop;
        }
        body.Margin = compact ? new Thickness(8, 7, 8, 8) : new Thickness(6);

        var workArea = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "*,Auto"),
            Children = { body, pane }
        };
        if (!compact)
        {
            Grid.SetColumn(pane, 1);
            workArea.SizeChanged += (_, args) => timeline.FitDesktopTimeline(args.NewSize.Height);
        }
        InitializeSyncActivity();
        workspaceRoot = new DockPanel { Children = { toolbar, syncActivity, workArea }, IsVisible = false };
        DockPanel.SetDock(toolbar, Dock.Bottom);
        editorLayers = new Grid { Children = { workspaceRoot, projects } };
        Content = compact
            ? new InputPaneAwareDecorator { Behavior = InputPaneAwareBehavior.Resize, Child = editorLayers }
            : editorLayers;
        ApplyScriptDefaults();
        toolbar.SetAccount(actor.Name, null, EditorStrings.Get("On this device"), false, false);
        SelectWorkspace(WorkspaceSection.Media);
        toolbar.Selected += next => SelectWorkspace(next);
        toolbar.Account.Click += (_, _) => TogglePane(toolbar.Account, "Account", accountPanel);
        sessionPanel.Button.Click += (_, _) => TogglePane(sessionPanel.Button, "Session", sessionPanel.Content);
        toolbar.Inspector.Click += (_, _) => TogglePane(toolbar.Inspector, "Inspector", timeline.Inspector);
        toolbar.Projects.Click += async (_, _) => await ShowProjectsAsync();
        toolbar.Settings.Click += (_, _) => ShowSettings();
        pane.Closed += ClosePane;
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            if (settingsScreen?.IsVisible == true) { args.Handled = true; CloseSettings(); return; }
            if (projects.IsVisible && HasOpenProject) { args.Handled = true; CloseProjects(); return; }
            if (panelButton is null) return;
            args.Handled = true;
            ClosePane();
        };

        connect.Click += async (_, _) => await OpenWorkspaceAsync(linkServer: true);
        saveFolder.Click += async (_, _) => await SaveToFolderAsync();
        folderTimer.Tick += OnFolderTimer;
        saveTimer.Tick += OnSaveTimer;
        disconnect.Click += async (_, _) =>
        {
            projectId.Text = currentId;
            await OpenWorkspaceAsync(linkServer: false);
            token.Clear();
        };
        displayName.LostFocus += async (_, _) => await UpdateActorAsync();
        timeline.Activated += async () => await PublishActivityAsync("Timeline");
        timeline.PendingAppearanceChanged += UpdateProjectSaveStatus;
        script.GotFocus += async (_, _) => await PublishActivityAsync("Script");
        clipList.SelectionChanged += JumpToClip;
        script.TextChanged += ScriptChanged;
        script.TextArea.SelectionChanged += (_, _) => TrackSelection();
        script.TextArea.Caret.PositionChanged += (_, _) =>
        {
            TrackSelection();
            var line = script.TextArea.Caret.Line;
            if (markdown.ActiveLine == line) return;
            markdown.ActiveLine = line;
            markdown.Redraw();
        };
        DetachedFromVisualTree += OnClosed;
        Loaded += async (_, _) =>
        {
            host = TopLevel.GetTopLevel(this);
            if (host is not null) host.BackRequested += OnBackRequested;
            folderTimer.Start();
            saveTimer.Start();
            EditorStrings.Changed += OnLanguageChanged;
            var configured = Environment.GetEnvironmentVariable("ANIMASTORY_PROJECT");
            try
            {
                if (!string.IsNullOrWhiteSpace(configured)) await OpenFromProjectsAsync(configured);
                else projects.Refresh();
            }
            catch (Exception error) { projects.Refresh(error.Message); }
        };
        RefreshPreview();
    }

    private void OnLanguageChanged()
    {
        RefreshStatus();
        RefreshSyncActivity();
        sessionPanel.Localize();
        timeline.Localize();
        projects.Localize();
        if (scriptModeButton is not null)
            ToolTip.SetTip(scriptModeButton, EditorStrings.Get(scriptMode == ScriptMode.LivePreview ? "Live Preview" : scriptMode.ToString()));
        UpdateProjectSaveStatus();
    }

    private void SelectWorkspace(WorkspaceSection next)
    {
        if (compactInspector?.IsOpen == true && next != WorkspaceSection.Video) ClosePane(restoreFocus: false);
        if (section == WorkspaceSection.Media && desktop is not null)
            sidebarWidth = desktop.ColumnDefinitions[0].Width;
        section = next;
        toolbar.SetSection(next);
        workspaceContent.Content = next switch
        {
            WorkspaceSection.Media => mediaPanel,
            WorkspaceSection.Script => scriptPanel,
            _ => videoPanel
        };
        if (desktop is not null && workspaceDivider is not null)
        {
            var showSide = next != WorkspaceSection.Video;
            var left = desktop.ColumnDefinitions[0];
            left.MinWidth = next == WorkspaceSection.Media ? 210 : 0;
            left.MaxWidth = next == WorkspaceSection.Media ? 530 : double.PositiveInfinity;
            left.Width = next switch
            {
                WorkspaceSection.Script => GridLength.Star,
                WorkspaceSection.Media => sidebarWidth,
                _ => new GridLength(0)
            };
            desktop.ColumnDefinitions[2].Width = GridLength.Star;
            desktop.ColumnDefinitions[1].Width = new GridLength(showSide ? 6 : 0);
            workspaceDivider.IsVisible = showSide;
            workspaceContent.IsVisible = showSide;
        }
        UpdatePreviewVisibility();
        _ = PublishActivityAsync();
    }

    private void TogglePane(Button origin, string title, Control content)
    {
        if (panelButton == origin)
        {
            ClosePane();
            return;
        }
        if (panelButton is { } previous) WorkspaceToolbar.SetActive(previous, false);
        panelButton = origin;
        WorkspaceToolbar.SetActive(origin, true);
        if (compactInspector is not null && origin == toolbar.Inspector)
        {
            pane.Dismiss(immediate: true);
            SelectWorkspace(WorkspaceSection.Video);
            compactInspector.Show(title, content);
            UpdateCompactInspectorTracks();
        }
        else
        {
            if (compactInspector?.IsVisible == true)
            {
                compactInspector.Dismiss(immediate: true);
                timeline.Tracks.IsVisible = true;
            }
            if (compact) timeline.StopPlayback();
            pane.Show(title, content);
        }
        UpdatePreviewVisibility();
    }

    private void ClosePane() => ClosePane(restoreFocus: true);

    private void UpdateCompactInspectorTracks() =>
        timeline.Tracks.IsVisible = compactInspector?.IsOpen != true || !timeline.HasSelectedClip;

    private void ClosePane(bool restoreFocus)
    {
        if (panelButton is null) return;
        pane.Dismiss();
        if (compactInspector?.IsVisible == true)
        {
            compactInspector.Dismiss();
            timeline.Tracks.IsVisible = true;
        }
        var button = panelButton;
        WorkspaceToolbar.SetActive(button, false);
        panelButton = null;
        if (restoreFocus) button.Focus();
        UpdatePreviewVisibility();
    }

    private void UpdatePreviewVisibility() =>
        timeline.SetVisible(workspaceRoot.IsVisible && settingsScreen?.IsVisible != true && (!compact || section == WorkspaceSection.Video));

    private async void OnBackRequested(object? sender, RoutedEventArgs args)
    {
        if (compact && host?.OpenedPopups.LastOrDefault(popup => popup.IsLightDismissEnabled) is { } popup)
        {
            while (popup.OpenedPopups.LastOrDefault() is { } nested) popup = nested;
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            args.Handled = true;
            return;
        }
        if (settingsScreen?.IsVisible == true) { args.Handled = true; CloseSettings(); return; }
        if (projects.IsVisible && HasOpenProject) { args.Handled = true; CloseProjects(); return; }
        if (!workspaceRoot.IsVisible) return;
        args.Handled = true;
        if (panelButton is not null) ClosePane();
        else await ShowProjectsAsync();
    }

    private static Control Panel(string title, ListBox list)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        grid.Children.Add(EditorStrings.Title(title));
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
                    Text = clip.Start is null ? EditorStrings.Format("Text removed · {0}", clip.Quote) : clip.Quote,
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

    private async Task OpenWorkspaceAsync(bool linkServer, IStorageFolder? restore = null, WorkspaceFolderLink? location = null)
    {
        if (switching || lifetime.IsCancellationRequested) return;
        var id = projectId.Text?.Trim() ?? "";
        try { ProjectConnection.ValidateProjectId(id); }
        catch (ArgumentException error) { status.Text = error.Message; return; }
        if (!linkServer && restore is null && connection?.Shared.Sync is null && currentId == id) return;
        var previousId = currentId;
        var serverAddress = address.Text ?? "";
        var accessToken = token.Text ?? "";
        switching = true;
        connect.IsEnabled = false;
        status.Text = EditorStrings.Get(linkServer ? "Linking workspace…" : "Opening workspace…");
        script.IsReadOnly = true;
        RefreshActions();
        var directory = Path.Combine(WorkspaceRoot, id);
        try
        {
            await ReleaseReplicaAsync();
            var replica = linkServer
                ? await ProjectConnection.OpenAsync(serverAddress, id, accessToken, lifetime.Token, workspaceDirectory: directory)
                : await ProjectConnection.OpenLocalAsync(id, directory, lifetime.Token);
            try
            {
                if (restore is not null)
                {
                    await WorkspaceFolders.RestoreAsync(restore, id, directory, replica, lifetime.Token);
                    WorkspaceFolders.Remember(directory, location!);
                }
                await UseReplicaAsync(replica, id);
            }
            catch
            {
                if (replica != connection) await replica.DisposeAsync();
                throw;
            }
            ClosePane();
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
            connect.IsEnabled = true;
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
        saveProgress = new SaveProgress(replica);
        ObserveTransfers(replica.Timeline);
        folderLink = WorkspaceFolders.ReadLink(Path.Combine(WorkspaceRoot, id));
        storageNotice.Text = folderLink?.Label ?? EditorStrings.Get("Stored on this device");
        if (replica.Timeline is not null) replica.Timeline.Changed += WorkspaceChanged;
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
        UpdateProjectName(id);
        projects.IsVisible = false;
        workspaceRoot.IsVisible = true;
        UpdatePreviewVisibility();
        previousScriptInput = previousScriptAction = default;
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
        RefreshStatus();
        try { File.WriteAllText(ProfileFile, JsonSerializer.Serialize(actor)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private async Task PublishActivityAsync(string? section = null)
    {
        if (connection is not { } current || lifetime.IsCancellationRequested) return;
        var activity = section ?? this.section.ToString();
        await current.Session.SetActivityAsync(activity);
    }

    private void OnReplicaUpdated(BcrdtUpdateEventArgs update)
    {
        if (update.Transaction.Local) MarkProjectChange();
        WorkspaceChanged();
        Dispatcher.UIThread.Post(RefreshDocument);
    }
    private void OnStatusChanged(BcrdtConnectionStatus _) => Dispatcher.UIThread.Post(() => { RefreshStatus(); RefreshSyncActivity(); });
    private void OnSynced() => Dispatcher.UIThread.Post(() => { RefreshStatus(); RefreshSyncActivity(); });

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
        status.Text = EditorStrings.Get(connected ? "Synced" : connection.Shared.Sync is null ? "On this device" : "Offline · reconnecting");
        toolbar.SetAccount(actor.Name, projectDisplayName ?? currentId, status.Text, connected, connection.Shared.Sync is not null && !connected);
        disconnect.IsVisible = connection.Shared.Sync is not null;
        sessionPanel.SetContext(currentId, projectDisplayName, connection.Server, folderLink?.Label);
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
        markdown.Reading = scriptMode == ScriptMode.Reading;
        markdown.Preview = scriptMode != ScriptMode.Source;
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

    private void JumpToClip(object? sender, SelectionChangedEventArgs args)
    {
        if (clipList.SelectedIndex < 0 || clipList.SelectedIndex >= clips.Count ||
            clips[clipList.SelectedIndex].Start is not int start) return;
        SelectWorkspace(WorkspaceSection.Script);
        var clip = clips[clipList.SelectedIndex];
        if (start + clip.Length > script.Document.TextLength) return;
        script.Focus();
        script.Select(start, clip.Length);
        script.ScrollToLine(script.Document.GetLineByOffset(start).LineNumber);
    }

    private async void OnClosed(object? sender, EventArgs args)
    {
        if (host is not null) host.BackRequested -= OnBackRequested;
        EditorStrings.Changed -= OnLanguageChanged;
        await CloseProjectAsync();
    }

    public void PauseMedia()
    {
        timeline.StopPlayback();
        if (connection is { } source && currentId is { } id && folderWriter.CurrentCount != 0)
            _ = FlushFolderAsync(source, id, folderLink, force: false);
    }

    public async Task CloseProjectAsync()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        folderTimer.Stop();
        saveTimer.Stop();
        try { await ReleaseReplicaAsync(); }
        finally { timeline.Dispose(); }
        lifetime.Dispose();
    }

    private async Task ReleaseReplicaAsync()
    {
        await timeline.FlushAppearancesAsync();
        if (binding is not null)
        {
            binding.Changed -= RefreshDocument;
            binding.Dispose();
            binding = null;
        }
        if (connection is { } closing)
        {
            connection = null;
            saveProgress = null;
            projectDisplayName = null;
            UpdateProjectSaveStatus();
            ObserveTransfers(null);
            if (closing.Timeline is not null) closing.Timeline.Changed -= WorkspaceChanged;
            sessionPanel.SetSession(null);
            if (!lifetime.IsCancellationRequested) timeline.SetWorkspace(null);
            closing.Shared.Crdt.Updated -= OnReplicaUpdated;
            if (closing.Shared.Sync is { } sync)
            {
                sync.StatusChanged -= OnStatusChanged;
                sync.Synced -= OnSynced;
            }
            if (currentId is { } id) await FlushFolderAsync(closing, id, folderLink, force: true);
            await closing.DisposeAsync();
            folderLink = null;
        }
    }
}
