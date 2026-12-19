using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Bit.Bcrdt;
using System.Text.Json;

namespace Animastory;

public sealed partial class EditorView : UserControl
{
    private static readonly string WorkspaceRoot = Path.Combine(AppData.Root, "workspaces");
    private static readonly string ProfileFile = Path.Combine(AppData.Root, "profile.json");
    private readonly TextBox address = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5087", PlaceholderText = "Server address", MinWidth = 210 };
    private readonly TextBox projectId = new() { PlaceholderText = "Project ID", MinWidth = 100 };
    private readonly TextBox token = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN"), PasswordChar = '●', PlaceholderText = "Access token", MinWidth = 140 };
    private readonly Button connect = EditorStrings.Button("Link server", primary: true);
    private readonly TextBlock status = EditorTheme.Label("");
    private readonly TextBlock serverError = new()
    {
        IsVisible = false,
        TextWrapping = TextWrapping.Wrap,
        Foreground = EditorTheme.DangerText
    };
    private readonly Button disconnect = EditorStrings.Button("Disconnect server");
    private readonly TextBox displayName = new() { MaxLength = 60 };
    private readonly TextEditor script = new() { WordWrap = true, FontSize = 17, Padding = new Thickness(18), IsReadOnly = true };
    private readonly Func<string, string, CancellationToken, Task<ProjectConnection>> openLocalProject;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MarkdownView markdown;
    private BcrdtTextInputBinding? binding;
    private ProjectConnection? connection;
    private IReadOnlyList<ClipLink> clips = [];
    private bool rendering;
    private bool switching;
    private CancellationTokenSource? openingProject;
    private Task? openingProjectFinished;
    private bool returnFocusAfterCancellation;
    private string? linkedAccessToken;
    private readonly Border projectLoadingBar = new() { IsVisible = false };
    private readonly TextBlock projectLoadingText = EditorTheme.Label("");
    private readonly Button cancelProjectLoading = EditorStrings.IconButton("Cancel", quiet: true);
    internal bool IsOpeningProject => openingProject is not null;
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
    private GridLength sidebarWidth = GridLength.Star;
    private readonly bool compact;
    private WorkspaceSection section;
    private Button? panelButton;
    private readonly Grid editorLayers;
    private MediaPickerView? mediaPicker;
    private ClipSourcePickerView? replacementPicker;
    private MediaSourcePreviewView? sourcePreview;
    private TopLevel? host;
    private readonly SessionPanel sessionPanel;
    private readonly TimelineEditor timeline;
    private ProjectActor actor = ReadActor();
    private DateTimeOffset previousScriptInput;
    private DateTimeOffset previousScriptAction;

    public EditorView(IMediaBackend mediaBackend, bool compact = false)
        : this(mediaBackend, AppSettings.Load(), compact) { }

    internal EditorView(IMediaBackend mediaBackend, AppSettings settings, bool compact = false,
        Func<string, string, CancellationToken, Task<ProjectConnection>>? openLocalProject = null,
        IDeviceMediaSource? deviceMedia = null)
    {
        this.openLocalProject = openLocalProject ?? ProjectConnection.OpenLocalAsync;
        this.settings = settings;
        this.compact = compact;
        if (compact) address.Text = "https://animastory.vertoker.net";
        timeline = new TimelineEditor(mediaBackend, compact) { AutoFollow = settings.FollowTimeline };
        timeline.SourcePreviewRequested += (asset, path, origin) => OpenSourcePreview(mediaBackend, asset, path, origin);
        timeline.SelectedClipSourceChanged += () => { if (linkStrip.IsVisible) ShowCaretLinks(); };
        timeline.SelectReplacementSourceAsync = PickReplacementSourceAsync;
        if (deviceMedia is not null)
            timeline.SelectDeviceMediaAsync = cancellation => PickDeviceMediaAsync(deviceMedia, cancellation);
        timeline.SnapEnabled = settings.SnapEnabled;
        timeline.SnapChanged += value => { settings.SnapEnabled = value; settings.Save(); };
        EditorStrings.Bind(address, TextBox.PlaceholderTextProperty, "Server address");
        EditorStrings.Bind(projectId, TextBox.PlaceholderTextProperty, "Project ID");
        EditorStrings.Bind(token, TextBox.PlaceholderTextProperty, "Access token");
        sessionPanel = new SessionPanel(compact);
        toolbar = new WorkspaceToolbar(compact, sessionPanel.Button);
        toolbar.Undo.Click += (_, _) => DesktopUndo();
        toolbar.Redo.Click += (_, _) => DesktopRedo();
        pane = new WorkspacePane(compact);
        projects = new ProjectsView(this, compact, settings);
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
            Children = { EditorStrings.Label("Server address"), address, EditorStrings.Label("Project ID"), projectId,
                EditorStrings.Label("Access token"), token, connect, disconnect, serverError }
        };
        accountPanel = EditorTheme.DialogTabs(("Profile", EditorTheme.DialogScroll(profile)), ("Server", EditorTheme.DialogScroll(server)));
        disconnect.IsVisible = false;
        Avalonia.Automation.AutomationProperties.SetName(script, "Script");
        Avalonia.Automation.AutomationProperties.SetName(displayName, "Display name");

        scriptPanel = BuildScriptPanel();
        expandScript.Click += (_, _) =>
        {
            if (!ReturnFromLinkedClip()) SetPanelExpanded(!panelExpanded);
        };
        timeline.ExpandLibrary.Click += (_, _) => SetPanelExpanded(!panelExpanded);

        mediaPanel = timeline.Library;
        Control body;
        if (compact)
        {
            var edit = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), RowSpacing = 7 };
            compactInspector = new WorkspacePane(compact: true, inline: true);
            compactInspector.Closed += ClosePane;
            timeline.ClipSelectionChanged += UpdateCompactInspectorLayout;
            edit.SizeChanged += (_, _) =>
            {
                UpdateCompactInspectorLayout();
                if (FocusedInspectorField() is not { } field) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (field.IsFocused) field.BringIntoView();
                }, DispatcherPriority.Loaded);
            };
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
                ColumnDefinitions = new ColumnDefinitions("*,4,*"),
                RowDefinitions = new RowDefinitions("*,Auto")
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
        body.Margin = compact ? new Thickness(4) : default;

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
        editorLayers = new Grid { Children = { workspaceRoot, BuildActionNotice(), projects } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { BuildProjectLoadingBar(), editorLayers } };
        Grid.SetRow(editorLayers, 1);
        // Before Android 15 the activity already resizes the window around the IME.
        // Edge-to-edge activities handle the keyboard overlap inside the view.
        var resizeForInputPane = compact && (!OperatingSystem.IsAndroid() || OperatingSystem.IsAndroidVersionAtLeast(35));
        Content = resizeForInputPane
            ? new InputPaneAwareDecorator { Behavior = InputPaneAwareBehavior.Resize, Child = layout }
            : layout;
        ApplyScriptDefaults();
        toolbar.SetAccount(actor.Name, null, EditorStrings.Get("On this device"), false, false);
        SelectWorkspace(WorkspaceSection.Media);
        toolbar.Selected += next => SelectWorkspace(!compact && next == section ? WorkspaceSection.Video : next);
        toolbar.Account.Click += (_, _) => TogglePane(toolbar.Account, "Account", accountPanel);
        sessionPanel.Button.Click += (_, _) => TogglePane(sessionPanel.Button, "Session", sessionPanel.Content);
        toolbar.Inspector.Click += (_, _) => TogglePane(toolbar.Inspector, "Inspector", timeline.Inspector);
        toolbar.Projects.Click += async (_, _) => await ShowProjectsAsync();
        toolbar.Settings.Click += (_, _) =>
        {
            if (!compact && settingsScreen?.IsVisible == true) CloseSettings();
            else ShowSettings();
        };
        pane.Closed += ClosePane;
        RegisterWorkspaceShortcuts();
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            if (mediaPicker is not null) { args.Handled = true; mediaPicker.Cancel(); return; }
            if (replacementPicker is not null) { args.Handled = true; replacementPicker.Cancel(); return; }
            if (sourcePreview is { } preview) { args.Handled = true; preview.RequestClose(); return; }
            if (settingsScreen?.IsVisible == true) { args.Handled = true; CloseSettings(); return; }
            if (projects.IsVisible && HasOpenProject) { args.Handled = true; CloseProjects(); return; }
            if (section == WorkspaceSection.Script && CloseScriptSearch()) { args.Handled = true; return; }
            if (section == WorkspaceSection.Script && CloseScriptExtraTools()) { args.Handled = true; return; }
            if (panelExpanded) { args.Handled = true; SetPanelExpanded(false); return; }
            if (panelButton is null)
            {
                args.Handled = ReturnFromLinkedClip();
                return;
            }
            args.Handled = true;
            ClosePane();
        };

        connect.Click += async (_, _) =>
        {
            try { await OpenWorkspaceAsync(linkServer: true); }
            catch (OperationCanceledException) { }
        };
        saveFolder.Click += async (_, _) => await SaveToFolderAsync();
        saveTimer.Tick += OnSaveTimer;
        disconnect.Click += async (_, _) =>
        {
            try
            {
                if (await OpenWorkspaceAsync(linkServer: false, requestedId: currentId)) token.Clear();
            }
            catch (OperationCanceledException) { }
        };
        displayName.LostFocus += async (_, _) => await UpdateActorAsync();
        timeline.Activated += async () => await PublishActivityAsync("Timeline");
        timeline.PendingAppearanceChanged += UpdateProjectSaveStatus;
        script.GotFocus += async (_, _) => await PublishActivityAsync("Script");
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
            if (compact && host is not null) host.BackRequested += OnBackRequested;
            saveTimer.Start();
            EditorStrings.Changed += OnLanguageChanged;
            var configured = Environment.GetEnvironmentVariable("ANIMASTORY_PROJECT");
            try
            {
                if (!string.IsNullOrWhiteSpace(configured))
                {
#if DEBUG
                    if (compact && Environment.GetEnvironmentVariable("ANIMASTORY_TEST_LINK") == "1")
                        await OpenWorkspaceAsync(linkServer: true, requestedId: configured);
                    else
#endif
                        await OpenFromProjectsAsync(configured);
                }
                else projects.Refresh();
            }
            catch (OperationCanceledException) { projects.Refresh(); }
            catch (Exception error) { projects.Refresh(error.Message); }
#if DEBUG
            finally
            {
                if (compact)
                {
                    Environment.SetEnvironmentVariable("ANIMASTORY_PROJECT", null);
                    Environment.SetEnvironmentVariable("ANIMASTORY_TOKEN", null);
                    Environment.SetEnvironmentVariable("ANIMASTORY_TEST_LINK", null);
                }
            }
#endif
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
        if (scriptMoreButton is not null)
            ToolTip.SetTip(scriptMoreButton, EditorStrings.Get(scriptExtraTools?.IsVisible == true ? "Hide script tools" : "More script tools"));
        UpdateProjectSaveStatus();
    }

    private readonly Button expandScript = WorkspaceToolbar.DockButton("Expand panel", EditorIcons.Create(EditorIcon.Expand));
    private bool panelExpanded;
    private GridLength previousPanelWidth;

    private void SetPanelExpanded(bool expand, bool focusScript = true)
    {
        if (expand == panelExpanded || section is not (WorkspaceSection.Media or WorkspaceSection.Script)) return;
        if (expand) ClosePane(restoreFocus: false);
        panelExpanded = expand;
        toolbar.IsVisible = !expand;
        if (desktop is not null && workspaceDivider is not null)
        {
            if (expand) previousPanelWidth = desktop.ColumnDefinitions[0].Width;
            desktop.ColumnDefinitions[0].Width = expand ? GridLength.Star : previousPanelWidth;
            desktop.ColumnDefinitions[1].Width = new GridLength(expand ? 0 : 4);
            desktop.ColumnDefinitions[2].Width = expand ? new GridLength(0) : GridLength.Star;
            workspaceDivider.IsVisible = timeline.Preview.IsVisible = timeline.Tracks.IsVisible = !expand;
        }
        foreach (var b in new[] { expandScript, timeline.ExpandLibrary })
        {
            b.Content = EditorIcons.Create(expand ? EditorIcon.Restore : EditorIcon.Expand);
            var title = expand ? "Restore workspace" : "Expand panel";
            Avalonia.Automation.AutomationProperties.SetName(b, title);
            ToolTip.SetTip(b, EditorStrings.Get(title));
        }
        UpdatePreviewVisibility();
        if (focusScript && section == WorkspaceSection.Script && !script.IsReadOnly) script.TextArea.Focus();
    }

    private void SelectWorkspace(WorkspaceSection next)
    {
        if (section == WorkspaceSection.Script && next != section)
        {
            CloseScriptSearch(restoreFocus: false);
            CloseScriptExtraTools();
        }
        if (next != section && scriptLinkReturn is not null)
        {
            if (next == WorkspaceSection.Script && ReturnFromLinkedClip()) return;
            scriptLinkReturn = null;
        }
        CloseSourcePreview();
        replacementPicker?.Cancel();
        SetPanelExpanded(false, focusScript: next == WorkspaceSection.Script);
        if (compact && next == WorkspaceSection.Export) return;
        if (compactInspector?.IsOpen == true && next != WorkspaceSection.Video) ClosePane(restoreFocus: false);
        if (section == WorkspaceSection.Media && desktop is not null)
            sidebarWidth = desktop.ColumnDefinitions[0].Width;
        section = next;
        toolbar.SetSection(next);
        workspaceContent.Content = next switch
        {
            WorkspaceSection.Media => mediaPanel,
            WorkspaceSection.Script => scriptPanel,
            WorkspaceSection.Export => timeline.ExportPanel,
            _ => videoPanel
        };
        if (desktop is not null && workspaceDivider is not null)
        {
            var showSide = next != WorkspaceSection.Video;
            var left = desktop.ColumnDefinitions[0];
            left.MinWidth = next == WorkspaceSection.Media ? 210 : 0;
            left.MaxWidth = double.PositiveInfinity;
            left.Width = next switch
            {
                WorkspaceSection.Script or WorkspaceSection.Export => GridLength.Star,
                WorkspaceSection.Media => sidebarWidth,
                _ => new GridLength(0)
            };
            desktop.ColumnDefinitions[2].Width = GridLength.Star;
            desktop.ColumnDefinitions[1].Width = new GridLength(showSide ? 4 : 0);
            workspaceDivider.IsVisible = showSide;
            workspaceContent.IsVisible = showSide;
        }
        UpdatePreviewVisibility();
        _ = PublishActivityAsync();
    }

    private void TogglePane(Button origin, string title, Control content)
    {
        SetPanelExpanded(false);
        if (panelButton == origin)
        {
            ClosePane();
            return;
        }
        if (panelButton is { } previous) WorkspaceToolbar.SetActive(previous, false);
        panelButton = origin;
        timeline.ShowGizmos(origin == toolbar.Inspector);
        WorkspaceToolbar.SetActive(origin, true);
        if (compactInspector is not null && origin == toolbar.Inspector)
        {
            pane.Dismiss(immediate: true);
            SelectWorkspace(WorkspaceSection.Video);
            compactInspector.Show(title, content, timeline.InspectorHeading);
            UpdateCompactInspectorLayout();
        }
        else
        {
            if (compactInspector?.IsVisible == true)
            {
                compactInspector.Dismiss(immediate: true);
                UpdateCompactInspectorLayout();
            }
            if (compact) timeline.StopPlayback();
            pane.Show(title, content);
        }
        UpdatePreviewVisibility();
    }

    private void ClosePane() => ClosePane(restoreFocus: true);

    private TextBox? FocusedInspectorField() =>
        compactInspector?.IsOpen == true && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox field &&
        field.GetVisualAncestors().Contains(timeline.Inspector) ? field : null;

    private void UpdateCompactInspectorLayout()
    {
        if (compactInspector is null || videoPanel is not Grid editorLayout) return;
        var open = compactInspector.IsOpen;
        var height = editorLayout.Bounds.Height;
        var inputPane = TopLevel.GetTopLevel(this)?.InputPane;
        var editingWithLimitedSpace = FocusedInspectorField() is not null &&
            (inputPane is null ? height < TimelineEditor.MinHeightWithInspectorAndTracks + 80 : inputPane.State == InputPaneState.Open);
        var inspectorWeight = editingWithLimitedSpace || height < TimelineEditor.MinHeightWithInspectorAndTracks ? 2 : 1;
        editorLayout.RowDefinitions[1].Height = open && timeline.HasSelectedClip
            ? new GridLength(inspectorWeight, GridUnitType.Star) : GridLength.Auto;
        timeline.FitCompactTimeline(height, open, editingWithLimitedSpace);
    }

    private void ClosePane(bool restoreFocus)
    {
        if (panelButton is null) return;
        pane.Dismiss();
        if (compactInspector?.IsVisible == true)
        {
            compactInspector.Dismiss();
            UpdateCompactInspectorLayout();
        }
        var button = panelButton;
        WorkspaceToolbar.SetActive(button, false);
        panelButton = null;
        timeline.ShowGizmos(false);
        if (restoreFocus) button.Focus();
        UpdatePreviewVisibility();
    }

    private void UpdatePreviewVisibility() =>
        timeline.SetVisible(!panelExpanded && workspaceRoot.IsVisible && mediaPicker is null && sourcePreview is null && replacementPicker is null &&
            settingsScreen?.IsVisible != true && (!compact || section == WorkspaceSection.Video));

    private void OpenSourcePreview(IMediaBackend backend, MediaAsset asset, string path, Control origin)
    {
        if (sourcePreview is not null) return;
        var preview = new MediaSourcePreviewView(backend, asset, path, compact);
        sourcePreview = preview;
        preview.Closed += () => { CloseSourcePreview(); origin.Focus(); };
        UpdatePreviewVisibility();
        editorLayers.Children.Add(preview);
        preview.Show();
    }

    private void CloseSourcePreview()
    {
        if (sourcePreview is not { } preview) return;
        sourcePreview = null;
        preview.Dispose();
        editorLayers.Children.Remove(preview);
        UpdatePreviewVisibility();
        RestoreWorkspaceFocus();
    }

    private async Task<IReadOnlyList<MediaImportFile>> PickDeviceMediaAsync(IDeviceMediaSource source, CancellationToken cancellation)
    {
        using var picker = new MediaPickerView(source, cancellation);
        mediaPicker = picker;
        editorLayers.Children.Add(picker);
        UpdatePreviewVisibility();
        picker.Focus();
        try { return await picker.ChooseAsync(); }
        finally
        {
            editorLayers.Children.Remove(picker);
            mediaPicker = null;
            UpdatePreviewVisibility();
            RestoreWorkspaceFocus();
        }
    }

    private async Task<MediaAsset?> PickReplacementSourceAsync(IReadOnlyList<MediaAsset> assets, CancellationToken cancellation)
    {
        if (replacementPicker is not null) return null;
        var picker = new ClipSourcePickerView(assets, compact);
        replacementPicker = picker;
        editorLayers.Children.Add(picker);
        UpdatePreviewVisibility();
        try { return await picker.ChooseAsync(focusSearch: !compact, cancellation); }
        finally
        {
            editorLayers.Children.Remove(picker);
            replacementPicker = null;
            UpdatePreviewVisibility();
            if (workspaceRoot.IsVisible && settingsScreen?.IsVisible != true) timeline.FocusTimeline();
        }
    }

    private async void OnBackRequested(object? sender, RoutedEventArgs args)
    {
        if (compact && host?.OpenedPopups.LastOrDefault(popup => popup.IsLightDismissEnabled) is { } popup)
        {
            while (popup.OpenedPopups.LastOrDefault() is { } nested) popup = nested;
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            args.Handled = true;
            return;
        }
        if (mediaPicker is not null) { args.Handled = true; mediaPicker.Cancel(); return; }
        if (replacementPicker is not null) { args.Handled = true; replacementPicker.Cancel(); return; }
        if (sourcePreview is { } preview) { args.Handled = true; preview.RequestClose(); return; }
        if (settingsScreen?.IsVisible == true) { args.Handled = true; CloseSettings(); return; }
        if (projects.IsVisible && HasOpenProject) { args.Handled = true; CloseProjects(); return; }
        if (section == WorkspaceSection.Script && CloseScriptSearch()) { args.Handled = true; return; }
        if (section == WorkspaceSection.Script && CloseScriptExtraTools()) { args.Handled = true; return; }
        if (!workspaceRoot.IsVisible) return;
        args.Handled = true;
        if (panelExpanded) SetPanelExpanded(false);
        else if (panelButton is not null) ClosePane();
        else if (!ReturnFromLinkedClip()) await ShowProjectsAsync();
    }

    private static Control Panel(string title, ListBox list)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        grid.Children.Add(EditorStrings.Title(title));
        Grid.SetRow(list, 1);
        grid.Children.Add(list);
        return EditorTheme.Card(grid, new Thickness(10));
    }

    private static void Place(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private Control BuildProjectLoadingBar()
    {
        cancelProjectLoading.Content = EditorIcons.Create(EditorIcon.Close);
        cancelProjectLoading.MinWidth = cancelProjectLoading.MinHeight = compact ? 44 : 34;
        cancelProjectLoading.Click += (_, _) =>
        {
            returnFocusAfterCancellation = cancelProjectLoading.IsKeyboardFocusWithin;
            cancelProjectLoading.IsEnabled = false;
            projectLoadingText.Text = EditorStrings.Get("Cancelling…");
            openingProject?.Cancel();
        };
        projectLoadingText.VerticalAlignment = VerticalAlignment.Center;
        projectLoadingText.TextTrimming = TextTrimming.CharacterEllipsis;
        var progress = new ProgressBar { IsIndeterminate = true, Height = 2 };
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0, 4, 0),
            Children = { projectLoadingText, cancelProjectLoading }
        };
        Grid.SetColumn(cancelProjectLoading, 1);
        projectLoadingBar.Background = EditorTheme.Panel;
        projectLoadingBar.Child = new StackPanel { Children = { row, progress } };
        return projectLoadingBar;
    }

    private async Task<bool> OpenWorkspaceAsync(bool linkServer, IStorageFolder? restore = null,
        WorkspaceFolderLink? location = null, string? requestedId = null, CancellationToken cancellation = default)
    {
        if (IsOpeningProject || lifetime.IsCancellationRequested) return false;
        if (linkServer) { serverError.Text = ""; serverError.IsVisible = false; }
        var id = requestedId ?? projectId.Text?.Trim() ?? "";
        try { ProjectConnection.ValidateProjectId(id); }
        catch (ArgumentException error)
        {
            status.Text = error.Message;
            if (linkServer) { serverError.Text = error.Message; serverError.IsVisible = true; }
            return false;
        }
        if (!linkServer && restore is null && connection is { Shared.Sync: null } && currentId == id) return true;

        var previousId = currentId;
        var previousConnection = connection;
        var previousToken = linkedAccessToken;
        var initiatedFromProjects = projects.IsVisible && projects.IsKeyboardFocusWithin;
        var serverAddress = address.Text ?? "";
        var accessToken = token.Text ?? "";
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        openingProject = operation;
        returnFocusAfterCancellation = false;
        openingProjectFinished = finished.Task;
        projectLoadingText.Text = EditorStrings.Get(linkServer ? "Linking workspace…" : "Opening workspace…") + " " + id;
        projectLoadingBar.IsVisible = true;
        cancelProjectLoading.IsEnabled = true;
        connect.IsEnabled = disconnect.IsEnabled = false;
        projects.SetOpening(true);
        var directory = Path.Combine(WorkspaceRoot, id);

        async Task ReleasePreviousAsync()
        {
            switching = true;
            RefreshPreview();
            await ReleaseReplicaAsync();
        }

        ProjectConnection? replica = null;
        var restoreFocusAfterOpen = false;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            operation.Token.ThrowIfCancellationRequested();
            var needsCurrentCache = previousConnection is not null && previousId == id;
            if (linkServer)
            {
                Func<Task>? releaseCache = needsCurrentCache ? ReleasePreviousAsync : null;
                replica = await ProjectConnection.OpenServerAsync(serverAddress, id, accessToken, operation.Token,
                    workspaceDirectory: directory, beforeStorage: releaseCache);
            }
            else
            {
                if (needsCurrentCache) await ReleasePreviousAsync();
                replica = await openLocalProject(id, directory, operation.Token);
            }
            await PrepareReplicaAsync(replica, operation.Token);
            if (restore is not null)
            {
                await WorkspaceFolders.RestoreAsync(restore, id, directory, replica, operation.Token,
                    () => cancelProjectLoading.IsEnabled = false);
                WorkspaceFolders.Remember(directory, location!);
            }
            else
            {
                operation.Token.ThrowIfCancellationRequested();
                cancelProjectLoading.IsEnabled = false;
            }
            if (!switching) await ReleasePreviousAsync();
            restoreFocusAfterOpen = initiatedFromProjects && projects.IsVisible && settingsScreen?.IsVisible != true;
            await UseReplicaAsync(replica, id);
            if (connection == replica)
            {
                ProjectMetadataStore.RecordOpen(directory);
                if (!RestoreProjectView(id) && compact && previousId is null && section == WorkspaceSection.Media && timeline.HasTimelineClips)
                    SelectWorkspace(WorkspaceSection.Video);
            }
            linkedAccessToken = linkServer ? accessToken : null;
            projectId.Text = id;
            ClosePane();
            return true;
        }
        catch (Exception exception)
        {
            if (replica is not null && replica != connection) await replica.DisposeAsync();
            if (previousId is not null && connection is null && !lifetime.IsCancellationRequested)
            {
                var previousDirectory = Path.Combine(WorkspaceRoot, previousId);
                ProjectConnection? fallback = null;
                try
                {
                    if (previousConnection?.Server is { } server && previousToken is not null)
                    {
                        try
                        {
                            fallback = await ProjectConnection.OpenAsync(server.AbsoluteUri, previousId, previousToken,
                                lifetime.Token, workspaceDirectory: previousDirectory);
                        }
                        catch (Exception reconnect) when (reconnect is IOException or HttpRequestException or
                            TimeoutException or OperationCanceledException or InvalidOperationException) { }
                    }
                    fallback ??= await ProjectConnection.OpenLocalAsync(previousId, previousDirectory, lifetime.Token);
                    await PrepareReplicaAsync(fallback, lifetime.Token);
                    await UseReplicaAsync(fallback, previousId);
                    RestoreProjectView(previousId);
                    linkedAccessToken = fallback.Server is null ? null : previousToken;
                }
                catch (Exception recovery)
                {
                    if (fallback is not null && fallback != connection) await fallback.DisposeAsync();
                    status.Text = recovery.Message;
                }
            }
            if (exception is OperationCanceledException && operation.IsCancellationRequested)
                throw;
            status.Text = exception.Message;
            if (linkServer) { serverError.Text = exception.Message; serverError.IsVisible = true; }
            return false;
        }
        finally
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            var restoreAfterCancel = operation.IsCancellationRequested && returnFocusAfterCancellation &&
                (focused is null || focused == cancelProjectLoading);
            if (currentId is not null) projectId.Text = currentId;
            switching = false;
            openingProject = null;
            openingProjectFinished = null;
            projectLoadingBar.IsVisible = false;
            connect.IsEnabled = true;
            disconnect.IsEnabled = true;
            projects.SetOpening(false);
            if (!lifetime.IsCancellationRequested) RefreshPreview();
            if (restoreFocusAfterOpen && currentId == id && TopLevel.GetTopLevel(this) is Window { IsActive: true })
                RestoreWorkspaceFocus();
            else if (restoreAfterCancel && settingsScreen?.IsVisible != true && TopLevel.GetTopLevel(this) is Window { IsActive: true })
            {
                if (projects.IsVisible) projects.Focus();
                else RestoreWorkspaceFocus();
            }
            else if (initiatedFromProjects && projects.IsVisible && focused is null && settingsScreen?.IsVisible != true &&
                TopLevel.GetTopLevel(this) is Window { IsActive: true })
                projects.Focus();
            finished.TrySetResult();
        }
    }

    private async Task PrepareReplicaAsync(ProjectConnection replica, CancellationToken cancellation)
    {
        var name = displayName.Text?.Trim();
        if (!string.IsNullOrEmpty(name)) actor = actor with { Name = name };
        await replica.Session.SetActorAsync(actor, cancellation);
        await replica.Session.SetActivityAsync(section.ToString());
    }

    private async Task UseReplicaAsync(ProjectConnection replica, string id)
    {
        if (lifetime.IsCancellationRequested)
        {
            await replica.DisposeAsync();
            return;
        }
        var nextBinding = new BcrdtTextInputBinding(replica.Shared.Text("script"), action => Dispatcher.UIThread.Post(action));
        rendering = true;
        try
        {
            script.Text = nextBinding.Value;
            script.Document.UndoStack.ClearAll();
        }
        catch
        {
            nextBinding.Dispose();
            throw;
        }
        finally { rendering = false; }

        scriptDraftActive = false;
        scriptDraftPersistenceFailed = false;
        scriptSourceBaseline = null;
        connection = replica;
        replica.Timeline?.UseEditorCheckpoints();
        editHistory = CreateHistory(replica.Shared);
        saveProgress = new SaveProgress(replica) { Previous = await ProjectBackups.CaptureAsync(replica, id, Path.Combine(WorkspaceRoot, id)) };
        ObserveTransfers(replica.Timeline);
        folderLink = WorkspaceFolders.ReadLink(Path.Combine(WorkspaceRoot, id));
        storageNotice.Text = folderLink?.Label ?? EditorStrings.Get("Stored on this device");
        if (replica.Timeline is not null) replica.Timeline.Changed += WorkspaceChanged;
        sessionPanel.SetSession(replica.Session);
        binding = nextBinding;
        binding.Changed += RefreshDocument;
        replica.Shared.Crdt.Updated += OnReplicaUpdated;
        if (replica.Shared.Sync is { } sync)
        {
            sync.StatusChanged += OnStatusChanged;
            sync.Synced += OnSynced;
        }
        timeline.SetWorkspace(replica.Timeline);
        currentId = id;
        UpdateProjectName(id);
        projects.HideList(id);
        workspaceRoot.IsVisible = true;
        UpdatePreviewVisibility();
        previousScriptInput = previousScriptAction = default;
        RefreshDocument();
        RestoreScriptDraft();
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
        MarkProjectChange();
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
            if (binding.HasPendingChanges && !(scriptMode == ScriptMode.Source && scriptDraftActive))
            {
                var update = binding.CreateUpdate();
                if (PlainScriptText() == update.Expected)
                {
                    if (PlainScriptText() != update.Value)
                    {
                        script.Document.Replace(0, script.Document.TextLength, scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.Write(update.Value, connection.Project.Clips()) : update.Value);
                        // Remote edits must not be replayed as local undo commands.
                        script.Document.UndoStack.ClearAll();
                    }
                    var projected = ScriptLinksMarkdown.Read(script.Text ?? "");
                    var selectedStart = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.SourceOffset(projected, update.SelectionStart) : update.SelectionStart;
                    var selectedEnd = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.SourceOffset(projected, update.SelectionEnd) : update.SelectionEnd;
                    script.Select(selectedStart, selectedEnd - selectedStart);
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
                if (scriptMode == ScriptMode.Source) RefreshScriptProjection();
                ShowCaretLinks();
            }
            if (scriptMode == ScriptMode.Source && !scriptDraftActive) scriptSourceBaseline = SourceBaseline();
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
        var parsed = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.Read(script.Text ?? "") : null;
        if (parsed is { Valid: false }) { SaveScriptDraft(script.Text ?? ""); return; }
        var input = parsed?.Text ?? script.Text ?? "";
        var applied = current.Shared.Crdt.Transact(_ =>
        {
            if (parsed is not null && (scriptDraftPersistenceFailed || scriptSourceBaseline != SourceBaseline())) return false;
            var previousIds = parsed is null ? null : current.Project.Clips().Where(link => link.Start is not null).Select(link => link.Id).ToHashSet();
            binding.ApplyInput(input, ToPlainOffset(script.Text ?? "", script.SelectionStart), ToPlainOffset(script.Text ?? "", script.SelectionStart + script.SelectionLength));
            if (parsed is not null) current.Project.UpdateMarkdownLinks(parsed.Ranges, previousIds);
            if (parsed is not null) scriptSourceBaseline = SourceBaseline();
            return true;
        });
        if (!applied)
        {
            SaveScriptDraft(script.Text ?? "");
            NotifyAction(EditorStrings.Get("Script changed elsewhere; copy your draft, then discard it to reload"), error: true);
            return;
        }
        DeleteScriptDraft();
        if (!string.Equals(before, input, StringComparison.Ordinal))
        {
            var now = DateTimeOffset.UtcNow;
            if (now - previousScriptInput > TimeSpan.FromSeconds(2) || now - previousScriptAction > TimeSpan.FromSeconds(12))
            {
                current.Session.Record("Edited script");
                previousScriptAction = now;
            }
            previousScriptInput = now;
        }
        ShowCaretLinks();
        RefreshPreview();
    }

    private string PlainScriptText() => scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.Read(script.Text ?? "").Text : script.Text ?? "";

    private int ToPlainOffset(string text, int offset) => scriptMode == ScriptMode.Source
        ? ScriptLinksMarkdown.Read(text).Offsets[Math.Clamp(offset, 0, text.Length)] : offset;

    private void RefreshScriptProjection(int? caret = null)
    {
        if (binding is null || (scriptMode == ScriptMode.Source && scriptDraftActive)) return;
        var plainOffset = caret ?? ToPlainOffset(script.Text ?? "", script.CaretOffset);
        var value = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.Write(binding.Value, connection?.Project.Clips() ?? []) : binding.Value;
        if (scriptMode == ScriptMode.Source) scriptSourceBaseline = SourceBaseline();
        if (value == script.Text) return;
        var selected = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.SourceOffset(ScriptLinksMarkdown.Read(value), plainOffset) : Math.Clamp(plainOffset, 0, value.Length);
        var previous = rendering;
        rendering = true;
        try { script.Text = value; script.CaretOffset = selected; }
        finally { rendering = previous; }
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
            binding.SetSelection(ToPlainOffset(script.Text ?? "", script.SelectionStart), ToPlainOffset(script.Text ?? "", script.SelectionStart + script.SelectionLength));
        if (!rendering) ShowCaretLinks();
        RefreshActions();
    }

    private async void OnClosed(object? sender, EventArgs args)
    {
        if (compact && host is not null) host.BackRequested -= OnBackRequested;
        EditorStrings.Changed -= OnLanguageChanged;
        await CloseProjectAsync();
    }

    public void PauseMedia()
    {
        sourcePreview?.Pause();
        timeline.StopPlayback();
        RememberProjectView();
    }

    public async Task CloseProjectAsync() => await TryCloseProjectAsync();

    private bool closingProject;
    public async Task<bool> TryCloseProjectAsync()
    {
        if (lifetime.IsCancellationRequested) return true;
        if (closingProject) return false;
        closingProject = true;
        try
        {
            openingProject?.Cancel();
            if (openingProjectFinished is { } pending) await pending;
            switching = true;
            IsEnabled = false;
            await ReleaseReplicaAsync();
            lifetime.Cancel();
            saveTimer.Stop();
            timeline.Dispose();
            lifetime.Dispose();
            return true;
        }
        catch (Exception error)
        {
            NotifyAction(error.Message, error: true);
            return false;
        }
        finally
        {
            closingProject = false;
            switching = false;
            if (!lifetime.IsCancellationRequested) IsEnabled = true;
        }
    }

    private async Task ReleaseReplicaAsync()
    {
        scriptLinkReturn = null;
        CloseScriptSearch(restoreFocus: false);
        CloseScriptExtraTools();
        scriptQuery.Clear();
        CloseSourcePreview();
        replacementPicker?.Cancel();
        noticeTimer.Stop();
        actionNotice.IsVisible = false;
        timeline.CancelInspectorGesture();
        timeline.StopPlayback();
        RememberProjectView();
        await timeline.FlushAppearancesAsync();
        if (saveProgress is { } pending && currentId is { } saveId)
            await SaveBeforeReleaseAsync(pending, saveId);
        HideLinkStrip();
        if (binding is not null)
        {
            binding.Changed -= RefreshDocument;
            binding.Dispose();
            binding = null;
        }
        if (connection is { } closing)
        {
            editHistory?.Dispose();
            editHistory = null;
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
            await closing.DisposeAsync();
            folderLink = null;
        }
    }
}
