using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Animastory;

internal sealed partial class TimelineEditor : IDisposable
{
    internal const int MinHeightWithInspectorAndTracks = 340;

    private readonly IMediaBackend backend;
    private readonly PlaybackProfile? profile = PlaybackProfile.Create();
    private readonly PlaybackLane? nativeVideo;
    private readonly Dictionary<Guid, PlaybackLane> lanes = [];
    private readonly Grid viewport = new() { ClipToBounds = true, Background = EditorTheme.Canvas };
    private readonly Grid picture = new() { ClipToBounds = true, Background = Brushes.Black };
    private readonly ScrollViewer scroll;
    private readonly TimelineSurface surface;
    private readonly TimelineSurface.PlayheadOverlay playhead;
    private readonly SemaphoreSlim previewWorkers = new(2, 2);
    private readonly ClipActionsFlyout clipActions;
    private readonly StackPanel headings = new() { Background = EditorTheme.Surface };
    private readonly ScrollViewer trackScroll;
    private readonly Grid trackViewport;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer scrubPreview = new() { Interval = TimeSpan.FromMilliseconds(36) };
    private readonly Stopwatch clock = new();
    private static readonly Geometry PlayIcon = EditorIcons.Data(EditorIcon.Play);
    private static readonly Geometry PauseIcon = EditorIcons.Data(EditorIcon.Pause);
    private static readonly Geometry StartIcon = EditorIcons.Data(EditorIcon.Previous);
    private static readonly Geometry NextIcon = EditorIcons.Data(EditorIcon.Next);
    private readonly Button previous = EditorStrings.IconButton("Previous clip");
    private readonly Button next = EditorStrings.IconButton("Next clip");
    private readonly Button play = EditorStrings.IconButton("Play", primary: true);
    private readonly PathIcon playGlyph = EditorIcons.Create(EditorIcon.Play);
    private readonly Button add = Tool(EditorIcon.Import, "Import");
    private readonly Button libraryImport = EditorStrings.Button("Import");
    private readonly Button tracksMenu = Tool(EditorIcon.AddTrack, "+ Track");
    private readonly TextBlock positionLabel = EditorTheme.Label("", 12);
    private readonly TextBlock durationLabel = EditorTheme.Label("", 12);
    private readonly TextBlock inspectedName = EditorTheme.Title("", 15);
    private readonly TextBlock inspectedDetails = EditorTheme.Label("");
    private readonly Button clipAudio = Tool(EditorIcon.Narrate, "Mute clip audio");
    private readonly EditorNumberBox inspectedStart = new()
    {
        Minimum = 0, Maximum = 604800, Increment = 0.1m, FormatString = "0.###", Height = 31, MinHeight = 31,
        FontSize = 12, ShowButtonSpinner = false
    };
    private readonly StackPanel inspectedFields = new() { Spacing = 7 };
    private readonly InspectorAppearance inspectorAppearance;
    private readonly ScrollViewer inspectorScroll;
    private readonly Grid gizmoTools;
    private readonly DispatcherTimer appearanceTimer = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private readonly SemaphoreSlim appearanceWriter = new(1, 1);
    private readonly Dictionary<Guid, ClipAppearance> pendingAppearances = [];
    private Guid? appearanceGestureClip;
    private ClipAppearance appearanceGestureStart;
    private ClipAppearance? appearanceGesturePreviousPending;
    private TimelineClip? inspectedClip;
    private readonly ListBox libraryList = new() { Background = Brushes.Transparent };
    private readonly TextBlock libraryEmpty = EditorStrings.Label("No media imported");
    private readonly TextBlock libraryMessage = EditorTheme.Label("");
    private readonly TextBlock message = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock transferMessage = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock emptyPreview = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    private readonly Dictionary<string, MediaPreview> previews = new(StringComparer.Ordinal);
    private readonly HashSet<string> requestedPreviews = new(StringComparer.Ordinal);
    private readonly MenuItem split = EditorStrings.Menu("Split at playhead");
    private readonly MenuItem trimStart = EditorStrings.Menu("Trim start to playhead");
    private readonly MenuItem trimEnd = EditorStrings.Menu("Trim end to playhead");
    private readonly MenuItem move = EditorStrings.Menu("Move start to playhead");
    private readonly MenuItem moveTrack = EditorStrings.Menu("Move to track");
    private TimelineDocument document = new();
    private CancellationTokenSource workspaceLifetime = new();
    private WorkspaceTimeline? workspace;
    private PlaybackLane? topVideo;
    private Guid? selected;
    private TimelineTrack? selectedTrack;
    private long position;
    private bool revealRestoredPosition;
    private long clockStart;
    private bool scrubbing;
    private bool resumeAfterScrub;
    private long? decodedScrubPosition;
    private double zoom = .080;
    internal bool AutoFollow { get; set; } = true;
    internal bool ConfirmTrackRemoval { get; set; } = true;
    internal const int ManualScrollDelay = 3000;
    private long manualScrollUntil;
    private bool positioningView;
    private bool visible = true;
    private bool updatingPlayback;
    private bool loading;
    private bool clipChangeInFlight;
    private LibraryItem[] displayedAssets = [];

    public TimelineEditor(IMediaBackend backend, bool compact)
    {
        this.backend = backend;
        inspectorAppearance = new InspectorAppearance(compact);
        surface = new TimelineSurface { Previews = previews, TouchEditing = compact };
        Avalonia.Automation.AutomationProperties.SetName(surface, "Timeline ruler and media tracks");
        playhead = new TimelineSurface.PlayheadOverlay(surface) { IsHitTestVisible = false };
        surface.DragActivityChanged += () =>
        {
            if (surface.IsDraggingClip && clock.IsRunning) Pause();
            playhead.InvalidateVisual();
        };
        var timelineContent = new Grid { Children = { surface, playhead } };
        scroll = new ScrollViewer { Content = timelineContent, HorizontalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var applyStart = EditorStrings.Button("Set");
        applyStart.MinHeight = 31;
        applyStart.FontSize = 12;
        Avalonia.Automation.AutomationProperties.SetName(applyStart, "Set timeline start");
        Avalonia.Automation.AutomationProperties.SetName(inspectedStart, "Timeline start seconds");
        async Task CommitStartAsync()
        {
            if (inspectedClip is not { } clip || inspectedStart.Value is not decimal start) return;
            if (clip.StartMs / 1000m == start) return;
            var at = (long)decimal.Round(start * 1000, 0, MidpointRounding.AwayFromZero);
            if (surface.TimingGhost is { } ghost && ghost.Id == clip.Id) at = ghost.StartMs;
            surface.PreviewTiming(null);
            if (at != clip.StartMs) await MoveDraggedClipAsync(clip, document.TrackFor(clip), at);
            if (inspectedClip is { } current && current.Id == clip.Id && inspectedStart.Value == start)
                inspectedStart.Value = current.StartMs / 1000m;
        }
        applyStart.Click += async (_, _) => await CommitStartAsync();
        inspectedStart.Submitted += () => _ = CommitStartAsync();
        inspectedName.TextWrapping = inspectedDetails.TextWrapping = TextWrapping.Wrap;
        var timing = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6,
            Children = { inspectedStart, applyStart } };
        Grid.SetColumn(applyStart, 1);
        inspectedFields.Children.Add(new Separator { Margin = new Thickness(0, 6, 0, 3) });
        inspectedFields.Children.Add(EditorStrings.Title("Timing", 13));
        var adjustingStart = false;
        inspectedStart.ValueChanged += (_, e) =>
        {
            if (!adjustingStart || inspectedClip is not { } clip || e.NewValue is not decimal start) return;
            var track = document.TrackFor(clip);
            var target = Math.Clamp((long)Math.Round(start * 1000), 0, TimelineDocument.MaxTimeMs - clip.LengthMs);
            var at = surface.Snap(track, target, clip.LengthMs, clip.Id);
            surface.PreviewTiming(clip with { TrackId = track, StartMs = at });
            if (at * zoom < scroll.Offset.X || at * zoom >= scroll.Offset.X + scroll.Viewport.Width)
                MoveViewport(Math.Max(0, at * zoom - 50));
        };
        inspectedFields.Children.Add(NumericScrub.Label(EditorStrings.Label("Timeline start · s", 11), inspectedStart,
            0.1m, () => _ = CommitStartAsync(), started: () => { Pause(); adjustingStart = true; },
            completed: _ => { adjustingStart = false; surface.PreviewTiming(null); }, registerCancel: action => cancelTiming = action));
        inspectedFields.Children.Add(timing);
        BuildStillDuration();
        inspectorAppearance.IsVisible = false;
        inspectorAppearance.Changed += OnAppearanceChanged;
        inspectorAppearance.GestureStarted += BeginAppearanceGesture;
        inspectorAppearance.GestureCompleted += CompleteAppearanceGesture;
        appearanceTimer.Tick += async (_, _) =>
        {
            appearanceTimer.Stop();
            await RunTimelineActionAsync(FlushAppearancesAsync);
        };
        if (compact)
        {
            clipAudio.MinWidth = clipAudio.MinHeight = 44;
            inspectedName.TextWrapping = TextWrapping.NoWrap;
            inspectedName.TextTrimming = TextTrimming.CharacterEllipsis;
            inspectedName.VerticalAlignment = VerticalAlignment.Center;
        }
        clipAudio.Click += async (_, _) => await ToggleSelectedClipAudioAsync();
        var inspectorHeader = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6,
            Children = { inspectedName, clipAudio } };
        Grid.SetColumn(clipAudio, 1);
        var inspectorBody = new StackPanel
        {
            Spacing = compact ? 6 : 11,
            Margin = compact ? new Thickness(0, 3, 7, 2) : new Thickness(0, 7, 10, 2)
        };
        if (!compact) inspectorBody.Children.Add(inspectorHeader);
        if (compact) inspectorBody.Children.Add(inspectorAppearance);
        inspectorBody.Children.Add(inspectedDetails);
        if (!compact) inspectorBody.Children.Add(inspectorAppearance);
        inspectorBody.Children.Add(inspectedFields);
        inspectorScroll = EditorTheme.DialogScroll(inspectorBody);
        InspectorHeading = compact ? inspectorHeader : null;
        scroll.ScrollChanged += (_, _) =>
        {
            UpdateViewport();
            RevealRestoredPosition();
        };
        scroll.PropertyChanged += (_, change) =>
        {
            if (change.Property == ScrollViewer.OffsetProperty && !positioningView && clock.IsRunning)
                manualScrollUntil = Environment.TickCount64 + ManualScrollDelay;
        };
        surface.EdgePan += delta =>
        {
            if (!scrubbing && !surface.IsDraggingClip) return;
            MoveViewport(scroll.Offset.X + delta);
        };
        scroll.SizeChanged += (_, _) => ResizeTimeline();
        surface.Picked += (time, clip, track) =>
        {
            Activated?.Invoke();
            if (track is not null) SelectTrack(track, clip?.Id == selected ? null : clip?.Id);
            Seek(time);
        };
        surface.Scrubbed += ScrubTo;
        surface.ClipMoveRequested += (clip, track, start) => _ = MoveDraggedClipAsync(clip, track, start);
        surface.ClipResizeRequested += (clip, left, time) => _ = RunTimelineActionAsync(async () =>
        {
            if (workspace is not { } source) return;
            Pause();
            var cancel = workspaceLifetime.Token;
            var changed = await source.EditAsync(next => next.ApplyResize(clip, left, time), cancel, "Adjusted clip edge", clip.Asset.Name);
            cancel.ThrowIfCancellationRequested();
            if (changed && source.Snapshot().FindClip(clip.Id) is { } updated)
            {
                ShowClip(updated);
                // End is exclusive. A layer beginning between the last frame and
                // the cut must not appear over the outgoing video.
                if (!left) Seek(Math.Max(updated.StartMs, TimelineSurface.FrameStart(updated.EndMs - 1, 0)));
            }
        });
        scrubPreview.Tick += (_, _) => DecodeScrubPosition();

        viewport.Children.Add(picture);
        gizmoTools = BuildGizmos(compact);
        if (compact)
        {
            gizmoTools.IsVisible = false;
            Grid.SetRow(inspectorScroll, 1);
            Inspector = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 3,
                Children = { gizmoTools, inspectorScroll } };
        }
        else Inspector = inspectorScroll;
        viewport.Children.Add(emptyPreview);
        if (!backend.SupportsVideoComposition) nativeVideo = CreateLane(video: true);
        else
        {
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            picture.VerticalAlignment = VerticalAlignment.Center;
            viewport.SizeChanged += (_, args) =>
            {
                const double aspect = 16.0 / 9;
                picture.Width = Math.Min(args.NewSize.Width, args.NewSize.Height * aspect);
                picture.Height = picture.Width / aspect;
                ApplyAppearances();
            };
            picture.SizeChanged += (_, _) => ApplyAppearances();
        }
        var transport = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,*"), ColumnSpacing = compact ? 3 : 5,
            Margin = new Thickness(6, 0, 9, 0) };
        SetGlyph(previous, StartIcon, "Previous clip");
        SetGlyph(next, NextIcon, "Next clip");
        play.Content = playGlyph;
        foreach (var button in new[] { previous, play, next })
        {
            button.MinWidth = button.MinHeight = compact ? 44 : 38;
            button.Padding = new Thickness(6);
        }
        previous.Click += (_, _) => JumpToBoundary(forward: false);
        next.Click += (_, _) => JumpToBoundary(forward: true);
        Place(transport, previous, 1);
        Place(transport, play, 2);
        Place(transport, next, 3);
        var readingsSize = compact ? 10 : 11;
        var monitor = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var value in new[] { "1280 × 720", "30 FPS", "16:9" })
        {
            var reading = EditorTheme.Label(value, readingsSize);
            reading.LineHeight = compact ? 12 : 13;
            reading.TextTrimming = TextTrimming.CharacterEllipsis;
            monitor.Children.Add(reading);
        }
        Place(transport, monitor, 0);
        var timecodes = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { positionLabel, durationLabel } };
        positionLabel.Foreground = EditorTheme.Text;
        foreach (var label in new[] { positionLabel, durationLabel })
        {
            label.FontFamily = new FontFamily("monospace");
            label.FontSize = readingsSize;
            label.LineHeight = compact ? 14 : 15;
            label.TextAlignment = TextAlignment.Right;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        if (compact)
        {
            var fitIcon = (PathIcon)fitTimeline.Content!;
            fitTimeline.Content = null;
            fitIcon.Width = fitIcon.Height = 17;
            fitIcon.VerticalAlignment = VerticalAlignment.Center;
            var fitReadings = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 4,
                Children = { fitIcon, timecodes } };
            Grid.SetColumn(timecodes, 1);
            fitTimeline.Content = fitReadings;
            fitTimeline.MinHeight = fitTimeline.MinWidth = 44;
            fitTimeline.Padding = new Thickness(0);
            fitTimeline.HorizontalAlignment = HorizontalAlignment.Stretch;
            fitTimeline.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Place(transport, fitTimeline, 4);
        }
        else Place(transport, timecodes, 4);
        Avalonia.Automation.AutomationProperties.SetName(positionLabel, "Current time");
        Avalonia.Automation.AutomationProperties.SetName(durationLabel, "Total duration");
        var preview = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        preview.Children.Add(viewport);
        Grid.SetRow(transport, 1);
        preview.Children.Add(transport);
        Preview = EditorTheme.Card(preview, radius: 0);
        Preview.MinHeight = 112;

        var remove = EditorStrings.Menu("Remove clip");
        var copyClip = EditorStrings.Menu("Copy");
        var pasteClip = EditorStrings.Menu("Paste");
        var duplicateClip = EditorStrings.Menu("Duplicate clip");
        var replaceSource = EditorStrings.Menu("Replace source");
        var clipMenu = new ClipActionsFlyout
        {
            ItemsSource = new object[] { copyClip, pasteClip, duplicateClip, replaceSource, new Separator(), split,
                trimStart, trimEnd, move, moveTrack, new Separator(), remove }
        };
        clipMenu.Opening += (_, _) =>
        {
            BuildMoveTrackMenu();
            copyClip.IsEnabled = selected is not null;
            pasteClip.IsEnabled = CanPasteClip();
            duplicateClip.IsEnabled = selected is not null;
            replaceSource.IsEnabled = selected is not null && !clipChangeInFlight;
            foreach (var (item, label, command) in new (MenuItem, string, AppCommand?)[] {
                (copyClip, "Copy", AppCommand.Copy), (pasteClip, "Paste", AppCommand.Paste),
                (duplicateClip, "Duplicate clip", AppCommand.DuplicateClip), (replaceSource, "Replace source", null),
                (split, "Split at playhead", AppCommand.Split),
                (trimStart, "Trim start to playhead", AppCommand.TrimStart), (trimEnd, "Trim end to playhead", AppCommand.TrimEnd),
                (move, "Move start to playhead", AppCommand.MoveClip), (moveTrack, "Move to track", AppCommand.MoveTrack),
                (remove, "Remove clip", AppCommand.RemoveClip) })
            {
                if (compact)
                {
                    item.MinHeight = 44;
                    continue;
                }
                var hint = command is { } action ? ShortcutLabel?.Invoke(action) : null;
                var header = new Grid { Width = 260, ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
                header.Children.Add(new TextBlock { Text = EditorStrings.Get(label), TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center });
                var shortcut = new TextBlock { Text = hint ?? "", Foreground = EditorTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
                Grid.SetColumn(shortcut, 1);
                header.Children.Add(shortcut);
                item.Header = header;
            }
        };
        copyClip.Click += (_, _) => CopySelectedClip();
        pasteClip.Click += async (_, _) => await PasteClipAsync(false);
        duplicateClip.Click += async (_, _) => await PasteClipAsync(true);
        replaceSource.Click += async (_, _) => await ReplaceSelectedSourceAsync();
        surface.ClipContextRequested += (time, clip, track) =>
        {
            SelectTrack(track, clip.Id);
            Seek(time);
            ShowClipActions(PlacementMode.Pointer);
        };
        surface.Focusable = true;
        clipActions = clipMenu;
        split.Click += async (_, _) => await ChangeClipAsync(AppCommand.Split);
        trimStart.Click += async (_, _) => await ChangeClipAsync(AppCommand.TrimStart);
        trimEnd.Click += async (_, _) => await ChangeClipAsync(AppCommand.TrimEnd);
        move.Click += async (_, _) => await ChangeClipAsync(AppCommand.MoveClip);
        remove.Click += async (_, _) => await ChangeClipAsync(AppCommand.RemoveClip);
        add.Click += PickFiles;
        libraryImport.Click += PickFiles;
        var videoTrack = EditorStrings.Menu("Video track");
        var audioTrack = EditorStrings.Menu("Audio track");
        if (compact) videoTrack.MinHeight = audioTrack.MinHeight = 44;
        tracksMenu.Flyout = new MenuFlyout { ItemsSource = new[] { videoTrack, audioTrack } };
        videoTrack.Click += async (_, _) => await AddTrackFromUiAsync(MediaKind.Video);
        audioTrack.Click += async (_, _) => await AddTrackFromUiAsync(MediaKind.Audio);
        play.Click += (_, _) => { Activated?.Invoke(); TogglePlayback(); };
        timer.Tick += (_, _) => Tick();

        var tools = BuildTools(compact);

        var headingWidth = compact ? 64 : 78;
        var lanes = new Grid { ColumnDefinitions = new ColumnDefinitions { new(headingWidth, GridUnitType.Pixel), new(1, GridUnitType.Star) },
            ClipToBounds = true };
        Place(lanes, headings, 0);
        Place(lanes, scroll, 1);
        trackScroll = new ScrollViewer
        {
            Content = lanes, MaxHeight = compact ? 223 : 278,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
        };
        trackViewport = new Grid { Children = { trackScroll } };
        trackViewport.Children.Add(new Border
        {
            Background = EditorTheme.Surface, Width = headingWidth, Height = TimelineSurface.RulerHeight,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        });
        var rulerInput = surface.CreateRulerInput();
        rulerInput.Margin = new Thickness(headingWidth, 0, 0, 0);
        trackViewport.Children.Add(rulerInput);
        if (!compact)
        {
            var bars = new TimelineBars(trackViewport, scroll, trackScroll, headingWidth);
            trackViewport.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
            {
                if (bars.ScrollWheel(e))
                {
                    manualScrollUntil = Environment.TickCount64 + ManualScrollDelay;
                    e.Handled = true;
                    return;
                }
                var x = e.GetPosition(scroll).X;
                if (x < 0 || e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
                e.Handled = true;
                if (surface.IsScrubbing || e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
                manualScrollUntil = Environment.TickCount64 + ManualScrollDelay;
                if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
                    MoveViewport(scroll.Offset.X - delta * 64);
                }
                else if (e.Delta.Y != 0)
                    Zoom(Math.Pow(1.25, Math.Clamp(e.Delta.Y, -6, 6)), x);
            }, RoutingStrategies.Tunnel);
        }
        trackScroll.ScrollChanged += (_, _) =>
        {
            surface.RulerTop = trackScroll.Offset.Y;
            surface.ViewHeight = trackScroll.Viewport.Height;
            surface.InvalidateVisual();
            playhead.InvalidateVisual();
        };
        trackScroll.SizeChanged += (_, _) =>
        {
            surface.ViewHeight = trackScroll.Viewport.Height;
            surface.InvalidateVisual();
        };
        var tracksBody = new StackPanel { Spacing = compact ? 3 : 0 };
        tools.Margin = new Thickness(compact ? 0 : 4, 3);
        if (!compact) tracksBody.Children.Add(tools);
        tracksBody.Children.Add(trackViewport);
        if (compact) tracksBody.Children.Add(tools);
        tracksBody.Children.Add(transferMessage);
        tracksBody.Children.Add(message);
        Tracks = EditorTheme.Card(tracksBody, radius: 0);

        Library = BuildLibrary(compact);
        if (!compact) ExportPanel.Content = BuildExportPanel();
        SetWorkspace(null);
    }

    public Control Preview { get; }
    public Control Tracks { get; }
    public ContentControl ExportPanel { get; } = new();
    public Control Library { get; }
    public Control Inspector { get; }
    public Control? InspectorHeading { get; }
    public bool HasSelectedClip => inspectedClip is not null;
    internal bool HasTimelineClips => document.Clips.Count > 0;
    public void FitDesktopTimeline(double height) => trackScroll.MaxHeight = Math.Clamp(height - 300, 125, 278);

    public void FitCompactTimeline(double height, bool inspectorOpen, bool prioritizeField)
    {
        var minimumLanes = TimelineSurface.RulerHeight + TimelineSurface.TrackHeight;
        var twoLanes = minimumLanes + TimelineSurface.TrackHeight;
        trackViewport.IsVisible = !inspectorOpen || (!prioritizeField && height >= MinHeightWithInspectorAndTracks);
        trackScroll.MaxHeight = inspectorOpen ? Math.Clamp(height / 5, minimumLanes, twoLanes) : 223;
        Preview.MinHeight = inspectorOpen ? Math.Clamp(height / 4, 56, 112) : 112;
    }
    public event Action? Activated;
    public event Action? ClipSelectionChanged;
    internal event Action? PendingAppearanceChanged;
    internal bool HasPendingAppearance => pendingAppearances.Count > 0;

    public void SetWorkspace(WorkspaceTimeline? next)
    {
        CancelLibraryGesture();
        CancelLibraryMetadata();
        libraryMetadata.Clear();
        surface.CancelPendingDrag();
        CancelInspectorGesture();
        CancelScrub();
        Pause();
        if (workspace is not null) workspace.Changed -= OnWorkspaceChanged;
        workspaceLifetime.Cancel();
        workspaceLifetime.Dispose();
        workspaceLifetime = new CancellationTokenSource();
        appearanceTimer.Stop();
        pendingAppearances.Clear();
        PendingAppearanceChanged?.Invoke();
        ReleaseTransports();
        foreach (var preview in previews.Values) preview.Dispose();
        previews.Clear();
        requestedPreviews.Clear();
        workspace = next;
        copiedClip = null;
        copiedFrom = null;
        exportStatus.Text = "";
        document = new TimelineDocument();
        selected = null;
        selectedTrack = null;
        position = 0;
        revealRestoredPosition = false;
        zoom = .080;
        scroll.Offset = default;
        trackScroll.Offset = default;
        SetMessage(null);
        loading = false;
        if (workspace is not null) workspace.Changed += OnWorkspaceChanged;
        RefreshWorkspace(assetsChanged: true);
    }

    private void OnWorkspaceChanged() => Dispatcher.UIThread.Post(() => RefreshWorkspace(assetsChanged: true));

    private void RefreshWorkspace(bool assetsChanged)
    {
        var current = workspace?.Snapshot() ?? new TimelineDocument();
        var trackChanges = !document.Tracks.SequenceEqual(current.Tracks);
        var editsChanged = trackChanges || !document.Clips.SequenceEqual(current.Clips);
        document = current;
        if (editsChanged || assetsChanged) UpdateExportTracks();
        if (selected is Guid id && document.FindClip(id) is null) selected = null;
        surface.Document = document;
        var transfer = workspace?.TransferStatus;
        transferMessage.Text = transfer;
        transferMessage.IsVisible = !string.IsNullOrEmpty(transfer);
        if (editsChanged || assetsChanged)
        {
            if (position > document.DurationMs) Seek(document.DurationMs);
            RefreshTimeline();
            if (workspace is { } source)
            {
                var visibleAssets = surface.VisibleAssetNames();
                var additions = source.Assets()
                    .Where(asset => source.HasAsset(asset) && requestedPreviews.Add(asset.FileName))
                    .OrderByDescending(asset => visibleAssets.Contains(asset.FileName)).ToArray();
                if (additions.Length > 0) _ = LoadPreviewsAsync(source, additions, workspaceLifetime.Token);
                // A downloaded source can arrive after the playhead has entered its clip.
                if (nativeVideo?.Clip is { } v && v.Id == nativeVideo.Unavailable && source.HasAsset(v.Asset)) nativeVideo.Clip = null;
                foreach (var lane in lanes.Values)
                    if (lane.Clip is { } a && a.Id == lane.Unavailable && source.HasAsset(a.Asset)) lane.Clip = null;
            }
            RefreshLibrary();
            RefreshPlayback(seek: false);
        }
    }

    private void BuildMoveTrackMenu()
    {
        var clip = selected is Guid id ? document.FindClip(id) : null;
        if (clip is null) return;
        moveTrack.ItemsSource = document.Tracks.Where(track => track.Kind == clip.Asset.Kind && track.Id != document.TrackFor(clip))
            .Select(track =>
            {
                var menu = new MenuItem { Header = TrackLabel(track) };
                menu.Click += async (_, _) => await RunTimelineActionAsync(() => MoveClipAsync(clip.Id, track.Id, clip.StartMs));
                return menu;
            }).ToArray();
    }

    private async Task AddTrackFromUiAsync(MediaKind kind) =>
        await RunTimelineActionAsync(async () => await AddTrackAsync(kind));

    private async Task RunTimelineActionAsync(Func<Task> action)
    {
        try
        {
            Activated?.Invoke();
            await action();
            SetMessage(null);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { SetMessage(error.Message); }
    }

    internal async Task<TimelineTrack> AddTrackAsync(MediaKind kind)
    {
        var source = workspace ?? throw new InvalidOperationException("Open a workspace first.");
        var cancellation = workspaceLifetime.Token;
        var track = await source.EditAsync(timeline => timeline.AddTrack(kind), cancellation, $"Added {kind.ToString().ToLowerInvariant()} track");
        cancellation.ThrowIfCancellationRequested();
        RefreshWorkspace(assetsChanged: false);
        SelectTrack(track);
        var index = surface.Rows.ToList().FindIndex(row => row.Id == track.Id);
        Dispatcher.UIThread.Post(() =>
        {
            if (selectedTrack?.Id != track.Id) return;
            var top = TimelineSurface.RulerHeight + index * TimelineSurface.TrackHeight;
            var offset = trackScroll.Offset.Y;
            if (top < offset || top + TimelineSurface.TrackHeight > offset + trackScroll.Viewport.Height)
                trackScroll.Offset = new Vector(0, Math.Max(0, top - TimelineSurface.TrackHeight));
        }, DispatcherPriority.Background);
        return track;
    }

    internal async Task<TimelineClip> PlaceAssetAsync(MediaAsset asset, Guid track, long start)
    {
        var source = workspace ?? throw new InvalidOperationException("Open a workspace first.");
        var cancellation = workspaceLifetime.Token;
        var clip = await source.EditAsync(timeline => timeline.Overwrite(asset, track, start), cancellation, "Placed clip", asset.Name);
        cancellation.ThrowIfCancellationRequested();
        ShowClip(clip);
        return clip;
    }

    internal async Task MoveClipAsync(Guid id, Guid track, long start)
    {
        var source = workspace ?? throw new InvalidOperationException("Open a workspace first.");
        var cancellation = workspaceLifetime.Token;
        var moved = await source.EditAsync(timeline => timeline.Move(id, start, track), cancellation, "Moved clip");
        cancellation.ThrowIfCancellationRequested();
        if (!moved) throw new InvalidOperationException("Choose a compatible track and an open time range.");
        ShowClip(source.Snapshot().Clips.Single(clip => clip.Id == id));
    }

    private async Task MoveDraggedClipAsync(TimelineClip original, Guid track, long start)
    {
        if (workspace is not { } source) return;
        var cancellation = workspaceLifetime.Token;
        try
        {
            var expected = AppearanceFor(original);
            await FlushAppearancesAsync();
            var moved = await source.EditAsync(next =>
            {
                if (next.FindClip(original.Id) is not { } latest || !latest.SharesTiming(original) || latest.Visual != expected) return false;
                if (!next.CanPlace(original.Id, start, track)) return false;
                next.Overwrite(latest with { TrackId = track, StartMs = start });
                return true;
            }, cancellation, "Moved clip", original.Asset.Name);
            if (cancellation.IsCancellationRequested || workspace != source) return;
            if (!moved) { SetMessage("Choose a compatible track and an open time range."); return; }
            SetMessage(null);
            if (source.Snapshot().FindClip(original.Id) is { } clip) ShowClip(clip);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { SetMessage(error.Message); }
    }

    internal async Task<TimelineClip> ImportAsync(Stream input, string name, Guid? track, long? start)
    {
        var source = workspace ?? throw new InvalidOperationException("Open a workspace first.");
        var cancellation = workspaceLifetime.Token;
        var clip = await source.ImportAsync(input, name, backend.ProbeAsync, cancellation, track, start);
        cancellation.ThrowIfCancellationRequested();
        ShowClip(clip);
        return clip;
    }

    private void ShowClip(TimelineClip clip)
    {
        Pause();
        RefreshWorkspace(assetsChanged: true);
        if (document.FindClip(clip.Id) is not { } current) return;
        clip = current;
        SelectTrack(document.Tracks.First(track => track.Id == document.TrackFor(clip)), clip.Id);
        Seek(clip.StartMs);
        // Extent still reflects the old duration until layout finishes after an insertion.
        var source = workspace;
        Dispatcher.UIThread.Post(() =>
        {
            if (workspace != source || selected != clip.Id || position != clip.StartMs) return;
            scroll.UpdateLayout();
            // Seek may have clamped to the previous extent, leaving just the first
            // few pixels of a new clip in view. Frame the clip once layout catches up.
            var width = scroll.Viewport.Width;
            var start = clip.StartMs * surface.PixelsPerMs;
            var length = clip.LengthMs * surface.PixelsPerMs;
            var context = length >= width ? width * .18 : Math.Min(width * .18, (width - length) / 2);
            if (width > 0 && (start < scroll.Offset.X ||
                start + Math.Min(length, width * .8) > scroll.Offset.X + width))
                scroll.Offset = new Vector(Math.Max(0, start - context), scroll.Offset.Y);
            var row = surface.Rows.ToList().FindIndex(track => track.Id == document.TrackFor(clip));
            if (row < 0) return;
            trackScroll.UpdateLayout();
            var top = TimelineSurface.RulerHeight + row * TimelineSurface.TrackHeight;
            var offset = trackScroll.Offset.Y;
            var available = trackScroll.Viewport.Height;
            if (available > 0 && (top < offset + TimelineSurface.RulerHeight || top + TimelineSurface.TrackHeight > offset + available))
                trackScroll.Offset = new Vector(trackScroll.Offset.X, Math.Max(0, top - TimelineSurface.RulerHeight));
        }, DispatcherPriority.Background);
    }

    public void SetVisible(bool value)
    {
        if (visible == value) return;
        visible = value;
        if (!value)
        {
            CancelScrub();
            Pause();
            ReleaseTransports();
        }
        else
        {
            RefreshPlayback(seek: true);
            if (revealRestoredPosition) Dispatcher.UIThread.Post(RevealRestoredPosition, DispatcherPriority.Loaded);
        }
    }

    internal Func<CancellationToken, Task<IReadOnlyList<MediaImportFile>>>? SelectDeviceMediaAsync { get; set; }

    private async void PickFiles(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (workspace is not { } source || loading || sender is not Control origin) return;
        var picker = TopLevel.GetTopLevel(origin)?.StorageProvider;
        if (SelectDeviceMediaAsync is null && picker?.CanOpen != true) return;
        var cancellation = workspaceLifetime.Token;
        loading = true;
        RefreshControls();
        string? failure = null;
        IReadOnlyList<IStorageFile> nativeFiles = [];
        try
        {
            IReadOnlyList<MediaImportFile> files;
            if (SelectDeviceMediaAsync is { } chooseMedia)
                files = await chooseMedia(cancellation);
            else
            {
                nativeFiles = await picker!.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = EditorStrings.Get("Import media"),
                    AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType(EditorStrings.Get("Video, audio and images"))
                    { MimeTypes = ["video/*", "audio/*", "image/png", "image/jpeg"], Patterns = ["*.png", "*.jpg", "*.jpeg", "*.mp4", "*.webm", "*.mov", "*.mkv", "*.wav", "*.mp3", "*.m4a", "*.flac", "*.ogg", "*.aac", "*.avi", "*.opus", "*.m4v", "*.3gp"] }]
                });
                files = ImportFiles(nativeFiles);
            }
            failure = await ImportFilesAsync(source, files, placeOnTimeline: origin != libraryImport, cancellation);
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested) failure = error.Message;
        }
        finally
        {
            foreach (var file in nativeFiles) file.Dispose();
            if (!cancellation.IsCancellationRequested)
            {
                loading = false;
                if (failure is not null || message.Text == EditorStrings.Get("Importing media…")) SetMessage(failure);
                RefreshControls();
            }
        }
    }

    private static MediaImportFile[] ImportFiles(IEnumerable<IStorageFile> files) =>
        files.Select(file => new MediaImportFile(file.Name, _ => file.OpenReadAsync())).ToArray();

    private async Task<string?> ImportFilesAsync(WorkspaceTimeline source, IReadOnlyList<MediaImportFile> files,
        bool placeOnTimeline, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (files.Count > 0) SetMessage("Importing media…");
        string? failure = null;
        foreach (var file in files)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                await using var input = await file.OpenRead(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (placeOnTimeline) await ImportAsync(input, file.Name, null, null);
                else await source.ImportAssetAsync(input, file.Name, backend.ProbeAsync, cancellation);
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested)
            {
                failure = $"Could not import {file.Name}. {error.Message}";
            }
        }
        return failure;
    }

    private async Task LoadPreviewsAsync(WorkspaceTimeline source, IReadOnlyList<MediaAsset> assets, CancellationToken workspaceToken)
    {
        foreach (var asset in assets)
        {
            try
            {
                await previewWorkers.WaitAsync(workspaceToken);
                MediaPreview preview;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(workspaceToken);
                    timeout.CancelAfter(TimeSpan.FromMinutes(3));
                    preview = asset.IsStill
                        ? await MediaImages.AnalyzeAsync(source.AssetPath(asset), timeout.Token)
                        : await backend.AnalyzeAsync(source.AssetPath(asset), asset, timeout.Token);
                }
                finally { previewWorkers.Release(); }
                if (workspaceToken.IsCancellationRequested || !previews.TryAdd(asset.FileName, preview)) preview.Dispose();
                if (workspaceToken.IsCancellationRequested) return;
                if (surface.IsAssetVisible(asset.FileName)) surface.InvalidateVisual();
                if (libraryCards.TryGetValue(asset.FileName, out var card))
                    card.SetPreview(previews.GetValueOrDefault(asset.FileName));
                if (asset.IsStill) RefreshPlayback(seek: false);
            }
            catch (Exception) when (workspaceToken.IsCancellationRequested) { return; }
            catch (Exception error) { SetMessage(EditorStrings.Format("Preview data unavailable for {0}. {1}", asset.Name, error.Message)); }
        }
    }

    private async Task ChangeAsync(string action, long target, Func<TimelineDocument, Guid, Guid?> apply, bool clearSelection = false)
    {
        if (clipChangeInFlight || selected is not Guid id || workspace is not { } current) return;
        clipChangeInFlight = true;
        Activated?.Invoke();
        Pause();
        var cancel = workspaceLifetime.Token;
        try
        {
            await FlushAppearancesAsync();
            if (cancel.IsCancellationRequested || workspace != current) return;
            var detail = document.FindClip(id)?.Asset.Name;
            var updated = await current.EditAsync(next => apply(next, id), cancel, action, detail);
            if (cancel.IsCancellationRequested) return;
            if (updated is not Guid result)
            {
                SetMessage("Choose an open range on the same lane.");
                return;
            }
            SetMessage(null);
            if (selected == id) selected = clearSelection ? null : result;
            RefreshWorkspace(assetsChanged: false);
            if (!clock.IsRunning && position == target) Seek(Math.Min(target, document.DurationMs));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) { SetMessage(error.Message); }
        finally { clipChangeInFlight = false; RefreshControls(); }
    }

    private void TogglePlayback(bool resumeDrag = false)
    {
        if (scrubbing) return;
        if (clock.IsRunning) { Pause(); RefreshPlayback(seek: true); return; }
        if (document.DurationMs == 0) return;
        if (position == document.DurationMs) Seek(0);
        manualScrollUntil = 0;
        if (!resumeDrag) FollowPlayhead();
        clockStart = position;
        profile?.Start();
        clock.Restart();
        SetPlaying(true);
        timer.Start();
        RefreshControls();
    }

    private void Pause()
    {
        if (clock.IsRunning) SampleProfile(force: true);
        clock.Reset();
        timer.Stop();
        SetPlaying(false);
        RefreshControls();
        profile?.Pause();
    }

    private void Tick()
    {
        profile?.Tick();
        var elapsed = clock.ElapsedMilliseconds;
        var estimate = clockStart + elapsed;
        position = Math.Min(document.DurationMs, estimate);
        if (position >= document.DurationMs) Pause();
        RefreshPlayback(seek: !clock.IsRunning);
        RefreshControls();
        if (clock.IsRunning && AutoFollow && Environment.TickCount64 >= manualScrollUntil)
            FollowPlayhead();
        if (clock.IsRunning) SampleProfile();
    }

    private void SampleProfile(bool force = false)
    {
        if (profile is null) return;
        var probes = lanes.Values.Append(nativeVideo).Where(lane => lane?.Transport is IPlaybackProbe)
            .Select(lane => ((IPlaybackProbe)lane!.Transport, lane.Video));
        profile.ObserveAudio(probes);
        profile.Sample(position, probes, force);
    }

    internal void Seek(long next)
    {
        revealRestoredPosition = false;
        position = Math.Clamp(next, 0, document.DurationMs);
        if (clock.IsRunning)
        {
            clockStart = position;
            clock.Restart();
        }
        RefreshPlayback(seek: true);
        RefreshControls();
        FollowPlayhead();
    }

    internal void RestorePosition(long milliseconds)
    {
        Seek(milliseconds);
        revealRestoredPosition = position != 0;
        if (visible && revealRestoredPosition) Dispatcher.UIThread.Post(RevealRestoredPosition, DispatcherPriority.Loaded);
    }

    private void RevealRestoredPosition()
    {
        if (!revealRestoredPosition || !visible || scroll.Viewport.Width <= 0 || scroll.Extent.Width <= 0) return;
        revealRestoredPosition = false;
        FollowPlayhead();
    }

    private void ScrubTo(long next, bool finished)
    {
        if (!visible || document.DurationMs == 0) return;
        if (!scrubbing)
        {
            if (finished) return;
            scrubbing = true;
            resumeAfterScrub = clock.IsRunning;
            if (resumeAfterScrub) Pause();
            Activated?.Invoke();
            scrubPreview.Start();
        }

        position = Math.Clamp(next, 0, document.DurationMs);
        RefreshPlayhead();
        if (!finished) return;

        DecodeScrubPosition();
        var resume = resumeAfterScrub;
        CancelScrub();
        if (resume && position < document.DurationMs) TogglePlayback(resumeDrag: true);
        else RefreshControls();
    }

    private void DecodeScrubPosition()
    {
        if (decodedScrubPosition == position) return;
        RefreshPlayback(seek: true);
        decodedScrubPosition = position;
    }

    private void CancelScrub()
    {
        scrubPreview.Stop();
        scrubbing = false;
        resumeAfterScrub = false;
        decodedScrubPosition = null;
    }

    private void RefreshPlayback(bool seek)
    {
        if (!visible) return;
        var time = position == document.DurationMs ? Math.Max(0, position - 1) : position;
        updatingPlayback = true;
        topVideo = null;
        var hasVideo = false;
        if (nativeVideo is not null)
        {
            UpdateTransport(nativeVideo, document.At(MediaKind.Video, time), time, seek);
            topVideo = nativeVideo;
            hasVideo = SetLayerVisibility(nativeVideo);
        }
        for (var index = 0; index < document.Tracks.Count; index++)
        {
            var track = document.Tracks[index];
            var clip = document.At(track.Id, time);
            // Hiding a video layer leaves its embedded soundtrack audible.
            if (track.Disabled && (track.Kind == MediaKind.Audio || clip?.Audible != true)) clip = null;
            var composited = nativeVideo is null && track.Kind == MediaKind.Video;
            if (!composited && (clip?.Id == nativeVideo?.Clip?.Id || clip?.Asset.HasAudio != true)) clip = null;
            if (!lanes.TryGetValue(track.Id, out var lane))
            {
                if (clip is null) continue;
                lanes.Add(track.Id, lane = CreateLane(video: composited));
            }
            UpdateTransport(lane, clip, time, seek);
            if (composited && clock.IsRunning && clip is not null && clip.EndMs - time <= 800 &&
                lane.Transport is IVideoCutTransport cut && lane.PreparedAfter != clip.Id)
            {
                lane.PreparedAfter = clip.Id;
                var next = document.At(track.Id, clip.EndMs);
                if (next is { Asset.IsStill: false } && next.Asset != clip.Asset &&
                    workspace is { } source && source.HasAsset(next.Asset))
                    cut.PrepareCut(source.AssetPath(next.Asset), next.InMs);
            }
        }
        updatingPlayback = false;
        if (nativeVideo is null) PresentLayers();
        else
        {
            emptyPreview.IsVisible = !hasVideo;
            if (!hasVideo) UpdateEmptyPreview(time);
        }
    }

    // Keep the previous composition while the requested video frame is being extracted.
    // Called on the UI thread in the same pass that installs the decoded bitmap.
    private void PresentLayers()
    {
        if (!visible || nativeVideo is not null || updatingPlayback) return;
        if (!clock.IsRunning && lanes.Values.Any(lane => lane.Clip is { Asset.IsStill: false } &&
            lane.Transport.Surface is VlcVideoSurface { PendingSeek: true })) return;
        foreach (var lane in lanes.Values)
            if (lane.Transport.Surface is VlcVideoSurface surface) surface.PublishStill();
        topVideo = null;
        var hasVideo = false;
        for (var index = 0; index < document.Tracks.Count; index++)
        {
            var track = document.Tracks[index];
            if (track.Kind == MediaKind.Video && lanes.TryGetValue(track.Id, out var lane))
            {
                if (SetLayerVisibility(lane, track.Disabled) && LayerDisplay(lane) is { } display)
                {
                    display.ZIndex = index + 1;
                    hasVideo = true;
                    topVideo = lane;
                    ApplyAppearance(lane, display);
                }
            }
        }
        emptyPreview.IsVisible = !hasVideo;
        if (!hasVideo) UpdateEmptyPreview(position);
    }

    private void UpdateEmptyPreview(long time) => emptyPreview.Text = EditorStrings.Get(
        document.At(MediaKind.Video, time) is not null ? "Waiting for file" :
        document.DurationMs == 0 ? "Import video or audio" : "No video at the playhead");

    private PlaybackLane CreateLane(bool video)
    {
        var transport = backend.CreateTransport(video);
        transport.Failed += OnPlaybackError;
        if (transport.Surface is { } display)
        {
            display.IsVisible = false;
            picture.Children.Add(display);
        }
        var lane = new PlaybackLane(transport, video);
        if (video)
        {
            lane.Still = new Image { IsVisible = false, Stretch = Stretch.Uniform };
            picture.Children.Add(lane.Still);
        }
        if (transport.Surface is VlcVideoSurface decoder && backend.SupportsVideoComposition)
        {
            decoder.CoordinateStillFrames();
            decoder.SeekCompleted += PresentLayers;
        }
        if (profile is not null && transport.Surface is VlcVideoSurface surface)
            surface.NewFrameRendered += () => { if (clock.IsRunning && topVideo == lane) profile.Frame(); };
        return lane;
    }

    private static Control? LayerDisplay(PlaybackLane lane) =>
        lane.Clip?.Asset.IsStill == true ? lane.Still : lane.Transport.Surface;

    private bool SetLayerVisibility(PlaybackLane lane, bool hidden = false)
    {
        var still = lane.Clip?.Asset.IsStill == true;
        var frame = still && lane.Clip is { } clip && previews.TryGetValue(clip.Asset.FileName, out var preview)
            ? preview.Frames.FirstOrDefault() : null;
        if (lane.Still is { } image)
        {
            image.Source = frame;
            image.IsVisible = !hidden && still && lane.Unavailable is null && frame is not null;
        }
        if (lane.Transport.Surface is { } display) display.IsVisible = !hidden && !still && lane.Clip is not null && lane.Unavailable is null;
        if (hidden) return false;
        return still ? frame is not null && lane.Unavailable is null : lane.Clip is not null && lane.Unavailable is null;
    }

    private void ApplyAppearances()
    {
        handles.InvalidateVisual();
        foreach (var lane in lanes.Values)
            if (LayerDisplay(lane) is { } display) ApplyAppearance(lane, display);
    }

    private void ApplyAppearance(PlaybackLane lane, Control display)
    {
        if (lane.Clip is not { } clip) return;
        var appearance = AppearanceFor(clip);
        display.Opacity = appearance.Opacity;
        var angle = appearance.Rotation * Math.PI / 180;
        var (s, c) = Math.SinCos(angle);
        var matrix = new Matrix(c * appearance.ScaleX, s * appearance.ScaleX,
            -s * appearance.ScaleY, c * appearance.ScaleY,
            appearance.X * picture.Bounds.Width, appearance.Y * picture.Bounds.Height);
        if (display.RenderTransform is MatrixTransform existing)
        {
            if (existing.Matrix != matrix) existing.Matrix = matrix;
        }
        else
        {
            display.RenderTransformOrigin = RelativePoint.Center;
            display.RenderTransform = new MatrixTransform(matrix);
        }
    }

    private ClipAppearance AppearanceFor(TimelineClip clip) => pendingAppearances.GetValueOrDefault(clip.Id, clip.Visual);

    internal bool CancelInspectorGesture()
    {
        var active = appearanceGestureClip.HasValue || surface.TimingGhost is not null;
        handles.Cancel();
        cancelTiming?.Invoke();
        cancelDuration?.Invoke();
        inspectorAppearance.CancelGesture();
        return active;
    }

    internal bool CancelEditingGesture()
    {
        var dragging = surface.IsDraggingClip;
        surface.CancelPendingDrag();
        return CancelInspectorGesture() || dragging;
    }

    internal (TimelineClip Clip, long Time)? HistoryPlayhead()
    {
        return !clock.IsRunning && !scrubbing && inspectedClip is { } clip &&
            position >= clip.StartMs && position < clip.EndMs ? (clip, position) : null;
    }

    internal void RestoreHistoryPlayhead(TimelineClip before, long time)
    {
        if (clock.IsRunning || scrubbing || position != time || selected != before.Id ||
            workspace?.Snapshot().FindClip(before.Id) is not { } after ||
            (time >= after.StartMs && time < after.EndMs)) return;
        // Keep the frame of the selected clip in view when undo moves it out from under the cursor.
        var target = Math.Clamp(after.StartMs + before.SourceTime(time) - after.InMs, after.StartMs, after.EndMs - 1);
        RefreshWorkspace(assetsChanged: false);
        Seek(target);
    }

    private void BeginAppearanceGesture()
    {
        if (inspectedClip is not { } clip) return;
        if (pendingAppearances.Count > 0) _ = RunTimelineActionAsync(FlushAppearancesAsync);
        appearanceGestureClip = clip.Id;
        appearanceGestureStart = AppearanceFor(clip);
        appearanceGesturePreviousPending = pendingAppearances.TryGetValue(clip.Id, out var previous) ? previous : null;
        appearanceTimer.Stop();
    }

    private void CompleteAppearanceGesture(bool committed)
    {
        if (appearanceGestureClip is not Guid id) return;
        appearanceGestureClip = null;
        if (!committed || pendingAppearances.GetValueOrDefault(id) == appearanceGestureStart)
        {
            if (appearanceGesturePreviousPending is { } previous) pendingAppearances[id] = previous;
            else pendingAppearances.Remove(id);
            PendingAppearanceChanged?.Invoke();
            ApplyAppearances();
        }
        appearanceGesturePreviousPending = null;
        if (pendingAppearances.Count > 0) appearanceTimer.Start();
    }

    private void OnAppearanceChanged(ClipAppearance appearance)
    {
        if (workspace is null || inspectedClip is not { } clip || AppearanceFor(clip) == appearance) return;
        pendingAppearances[clip.Id] = appearance;
        PendingAppearanceChanged?.Invoke();
        ApplyAppearances();
        appearanceTimer.Stop();
        if (appearanceGestureClip is null) appearanceTimer.Start();
    }

    internal async Task FlushAppearancesAsync()
    {
        appearanceTimer.Stop();
        await appearanceWriter.WaitAsync();
        try
        {
            while (workspace is { } source && pendingAppearances.Count > 0)
            {
                var cancellation = workspaceLifetime.Token;
                var changes = pendingAppearances.Where(pair => pair.Key != appearanceGestureClip).ToArray();
                if (changes.Length == 0) break;
                await source.EditAsync(next =>
                {
                    foreach (var (id, appearance) in changes) next.SetAppearance(id, appearance);
                    return true;
                }, cancellation, "Adjusted clip appearance");
                cancellation.ThrowIfCancellationRequested();
                foreach (var (id, appearance) in changes)
                    if (pendingAppearances.TryGetValue(id, out var latest) && latest == appearance)
                        pendingAppearances.Remove(id);
                PendingAppearanceChanged?.Invoke();
                RefreshWorkspace(assetsChanged: false);
            }
        }
        finally { appearanceWriter.Release(); }
    }

    private void UpdateTransport(PlaybackLane lane, TimelineClip? next, long time, bool seek)
    {
        var current = lane.Clip;
        if (next is not null && current?.AudioMuted != next.AudioMuted) lane.Transport.SetMuted(next.AudioMuted);
        if (current == next || (current is not null && next is not null && current.SharesTiming(next)))
        {
            lane.Clip = next;
            if (seek && next is not null && !next.Asset.IsStill && lane.Unavailable is null) lane.Transport.Seek(next.SourceTime(time));
            return;
        }
        // A split still references the same decoder while playback runs through contiguous source time.
        var contiguous = !seek && current is not null && next is not null && current.Asset == next.Asset &&
            current.EndMs == next.StartMs && current.InMs + current.LengthMs == next.InMs;
        var sameAvailableSource = current is not null && next is not null && current.Asset == next.Asset &&
            lane.Unavailable is null && workspace?.HasAsset(next.Asset) == true;
        lane.Clip = next;
        lane.PreparedAfter = null;
        if (sameAvailableSource)
        {
            if (!contiguous && !next!.Asset.IsStill) lane.Transport.Seek(next.SourceTime(time));
            return;
        }
        lane.Unavailable = next is not null && workspace?.HasAsset(next.Asset) != true ? next.Id : null;
        var started = profile is null ? 0 : Stopwatch.GetTimestamp();
        if (next is not null && lane.Unavailable is null && workspace is { } source)
        {
            if (next.Asset.IsStill) lane.Transport.Clear();
            else if (lane.Video && current is not null && lane.Transport is IVideoCutTransport cut &&
                (current.EndMs == next.StartMs || current.StartMs == next.EndMs))
                cut.OpenCut(source.AssetPath(next.Asset), next.InMs, next.SourceTime(time), clock.IsRunning);
            else lane.Transport.Open(source.AssetPath(next.Asset), next.SourceTime(time), clock.IsRunning);
            profile?.Transition(!next.Asset.IsStill, started);
        }
        else
        {
            lane.Transport.Clear();
            profile?.Transition(false, started);
        }
    }

    private Task ChangeClipAsync(AppCommand command)
    {
        var target = position;
        return command switch
        {
            AppCommand.Split => ChangeAsync("Split clip", target, (copy, id) => copy.Split(id, target)?.Id),
            AppCommand.TrimStart => ChangeAsync("Trimmed clip start", target, (copy, id) => copy.TrimStart(id, target) ? id : null),
            AppCommand.TrimEnd => ChangeAsync("Trimmed clip end", target, (copy, id) => copy.TrimEnd(id, target) ? id : null),
            AppCommand.MoveClip => ChangeAsync("Moved clip", target, (copy, id) => copy.Move(id, target) ? id : null),
            AppCommand.RemoveClip => ChangeAsync("Removed clip", target, (copy, id) => copy.Remove(id) ? id : null, clearSelection: true),
            _ => Task.CompletedTask
        };
    }

    internal bool RunShortcut(AppCommand command, bool fromMedia)
    {
        if (workspace is null) return false;
        if (clipChangeInFlight && command is AppCommand.Split or AppCommand.TrimStart or AppCommand.TrimEnd or AppCommand.MoveClip or AppCommand.RemoveClip)
            return false;
        switch (command)
        {
            case AppCommand.Import:
                if ((fromMedia ? libraryImport : add) is { IsEnabled: true } importer)
                    PickFiles(importer, new Avalonia.Interactivity.RoutedEventArgs());
                else return false;
                break;
            case AppCommand.InsertAsset when fromMedia && libraryList.SelectedItem is not null: ShowInsertMenu(); break;
            case AppCommand.Play when play.IsEnabled: Activated?.Invoke(); TogglePlayback(); break;
            case AppCommand.PreviousClip when previous.IsEnabled: JumpToBoundary(false); break;
            case AppCommand.NextClip when next.IsEnabled: JumpToBoundary(true); break;
            case AppCommand.ClipActions or AppCommand.MoveTrack when selected is not null:
                ShowClipActions(PlacementMode.Bottom);
                break;
            case AppCommand.Split when split.IsEnabled:
            case AppCommand.TrimStart when trimStart.IsEnabled:
            case AppCommand.TrimEnd when trimEnd.IsEnabled:
            case AppCommand.MoveClip when move.IsEnabled:
            case AppCommand.RemoveClip when selected is not null:
                _ = ChangeClipAsync(command);
                break;
            case AppCommand.TimelineZoomIn: Zoom(2); break;
            case AppCommand.TimelineZoomOut: Zoom(0.5); break;
            case AppCommand.VideoTrack: _ = AddTrackFromUiAsync(MediaKind.Video); break;
            case AppCommand.AudioTrack: _ = AddTrackFromUiAsync(MediaKind.Audio); break;
            case AppCommand.DuplicateClip when selected is not null: _ = PasteClipAsync(true); break;
            case AppCommand.StepLeft: Seek(TimelineSurface.FrameStart(position, -1)); break;
            case AppCommand.StepRight: Seek(Math.Min(document.DurationMs, TimelineSurface.FrameStart(position, 1))); break;
            case AppCommand.TrackUp: SelectAdjacentTrack(-1); break;
            case AppCommand.TrackDown: SelectAdjacentTrack(1); break;
            default: return false;
        }
        return true;
    }

    public void StopPlayback() => Pause();

    internal long Position => position;
    internal event Action? PlayheadChanged;
    internal float[]? AudioPeaks(string name) => previews.GetValueOrDefault(name)?.Peaks;

    internal TimelineClip? PlayingNarration(IReadOnlyDictionary<Guid, ClipLink> linked)
    {
        if (linked.Count == 0) return null;
        foreach (var track in document.Tracks)
            if (!track.Disabled && track.Kind == MediaKind.Audio && lanes.TryGetValue(track.Id, out var lane) &&
                lane.Unavailable is null && lane.Clip is { Audible: true } clip && clip.StartMs <= position && position < clip.EndMs &&
                linked.ContainsKey(clip.Id)) return clip;
        return null;
    }
    internal bool IsPlaying => clock.IsRunning;
    internal void SetPlayback(bool playing)
    {
        if (playing != IsPlaying) TogglePlayback();
    }

    private void JumpToBoundary(bool forward)
    {
        if (NavigationBoundary(forward) is not long start) return;
        Activated?.Invoke();
        var clip = document.Clips.FirstOrDefault(clip => clip.StartMs == start && document.TrackFor(clip) == selectedTrack?.Id)
            ?? document.Clips.First(clip => clip.StartMs == start);
        SelectTrack(document.Tracks.First(track => track.Id == document.TrackFor(clip)), clip.Id);
        Seek(start);
    }

    private long? NavigationBoundary(bool forward)
    {
        var track = selectedTrack is { } selectedRow && document.HasClips(selectedRow.Id) ? selectedRow.Id : (Guid?)null;
        return document.ClipBoundary(position, forward, track);
    }

    private void SetPlaying(bool playing)
    {
        nativeVideo?.Transport.SetPlaying(playing);
        foreach (var lane in lanes.Values) lane.Transport.SetPlaying(playing);
    }

    private void ReleaseTransports()
    {
        topVideo = null;
        if (nativeVideo is not null)
        {
            nativeVideo.Clip = null;
            nativeVideo.Unavailable = null;
            SetLayerVisibility(nativeVideo);
            nativeVideo.Transport.Clear();
        }
        foreach (var lane in lanes.Values)
        {
            if (lane.Transport.Surface is { } display) picture.Children.Remove(display);
            if (lane.Still is { } still) { still.Source = null; picture.Children.Remove(still); }
            lane.Transport.Dispose();
        }
        lanes.Clear();
    }

    private void OnPlaybackError(string detail)
    {
        profile?.Error();
        Pause();
        SetMessage(detail);
    }

    private void RefreshTimeline()
    {
        surface.Document = document;
        var rows = document.Tracks.Where(track => track.Kind == MediaKind.Video).Reverse()
            .Concat(document.Tracks.Where(track => track.Kind == MediaKind.Audio)).ToArray();
        var selectedLane = selected is Guid selectedId && document.FindClip(selectedId) is { } current
            ? document.TrackFor(current) : selectedTrack?.Id;
        if (!surface.Rows.SequenceEqual(rows))
        {
            foreach (var id in lanes.Keys.Where(id => !rows.Any(t => t.Id == id)).ToArray())
            {
                var lane = lanes[id];
                if (lane.Transport.Surface is { } display) picture.Children.Remove(display);
                if (lane.Still is { } still) { still.Source = null; picture.Children.Remove(still); }
                lane.Transport.Dispose();
                lanes.Remove(id);
            }
            surface.Rows = rows;
            surface.Height = TimelineSurface.RulerHeight + rows.Length * TimelineSurface.TrackHeight;
            selectedTrack = rows.FirstOrDefault(track => track.Id == selectedLane);
            RefreshHeadings();
        }
        else if (selectedTrack?.Id != selectedLane)
        {
            selectedTrack = rows.FirstOrDefault(track => track.Id == selectedLane);
            RefreshHeadings();
        }
        ResizeTimeline();
        RefreshControls();
    }

    private void RefreshControls()
    {
        var clip = selected is Guid id ? document.FindClip(id) : null;
        if (inspectedClip != clip || inspectedFields.IsVisible != (clip is not null))
        {
            var selectionChanged = inspectedClip?.Id != clip?.Id;
            var sourceChanged = !selectionChanged && inspectedClip?.Asset != clip?.Asset;
            if (selectionChanged)
            {
                CancelInspectorGesture();
                inspectorScroll.ScrollToHome();
            }
            inspectedClip = clip;
            inspectedFields.IsVisible = clip is not null;
            UpdateInspectorLabels(clip);
            UpdateClipAudioButton(clip);
            inspectorAppearance.IsVisible = backend.SupportsVideoComposition && clip?.Asset.Kind == MediaKind.Video;
            gizmoTools.IsVisible = inspectorAppearance.IsVisible;
            if (inspectorAppearance.IsVisible && clip is not null) inspectorAppearance.Set(AppearanceFor(clip));
            stillDurationFields.IsVisible = clip?.Asset.IsStill == true;
            if (clip is not null)
            {
                inspectedStart.Value = clip.StartMs / 1000m;
                if (clip.Asset.IsStill) stillDuration.Value = clip.LengthMs / 1000m;
            }
            if (selectionChanged) ClipSelectionChanged?.Invoke();
            if (sourceChanged) SelectedClipSourceChanged?.Invoke();
        }
        var inside = !clipChangeInFlight && clip is not null && position > clip.StartMs && position < clip.EndMs;
        split.IsEnabled = trimStart.IsEnabled = trimEnd.IsEnabled = inside;
        RefreshTools(inside, clip is not null);
        handles.InvalidateVisual();
        move.IsEnabled = !clipChangeInFlight && clip is not null && clip.StartMs != position;
        moveTrack.IsEnabled = clip is not null && document.Tracks.Any(track =>
            track.Kind == clip.Asset.Kind && track.Id != document.TrackFor(clip));
        add.IsEnabled = libraryImport.IsEnabled = workspace is not null && !loading;
        tracksMenu.IsEnabled = workspace is not null;
        play.IsEnabled = document.DurationMs > 0;
        previous.IsEnabled = NavigationBoundary(forward: false) is not null;
        next.IsEnabled = NavigationBoundary(forward: true) is not null;
        var label = clock.IsRunning ? "Pause" : "Play";
        if (playGlyph.Data != (clock.IsRunning ? PauseIcon : PlayIcon)) playGlyph.Data = clock.IsRunning ? PauseIcon : PlayIcon;
        if (Avalonia.Automation.AutomationProperties.GetName(play) != label)
        {
            Avalonia.Automation.AutomationProperties.SetName(play, label);
            ToolTip.SetTip(play, EditorStrings.Get(label));
        }
        if (surface.Selection != selected)
        {
            surface.Selection = selected;
            surface.InvalidateVisual();
        }
        RefreshPlayhead();
    }

    private void UpdateClipAudioButton(TimelineClip? clip)
    {
        clipAudio.IsVisible = clip?.Asset.HasAudio == true;
        var muted = clip?.AudioMuted == true;
        var command = muted ? "Unmute clip audio" : "Mute clip audio";
        SetGlyph(clipAudio, EditorIcons.Data(muted ? EditorIcon.Muted : EditorIcon.Narrate), command);
        WorkspaceToolbar.SetActive(clipAudio, muted);
    }

    private async Task ToggleSelectedClipAudioAsync()
    {
        if (workspace is not { } source || inspectedClip is not { Asset.HasAudio: true } clip) return;
        var cancellation = workspaceLifetime.Token;
        var muted = !clip.AudioMuted;
        await RunTimelineActionAsync(async () =>
        {
            await source.EditAsync(model => model.SetAudioMuted(clip.Id, muted), cancellation,
                muted ? "Muted clip audio" : "Unmuted clip audio", clip.Asset.Name);
            cancellation.ThrowIfCancellationRequested();
            RefreshWorkspace(assetsChanged: false);
        });
    }

    internal void Localize()
    {
        UpdateInspectorLabels(inspectedClip);
        UpdateClipAudioButton(inspectedClip);
        UpdateEmptyPreview(position);
        ToolTip.SetTip(play, EditorStrings.Get(clock.IsRunning ? "Pause" : "Play"));
        RefreshHeadings();
        LocalizeLibrary();
        UpdateExportTracks();
    }

    private void UpdateInspectorLabels(TimelineClip? clip)
    {
        inspectedName.Text = clip?.Asset.Name ?? EditorStrings.Get("No clip selected");
        if (surface.TouchEditing) ToolTip.SetTip(inspectedName, clip?.Asset.Name);
        inspectedDetails.Text = clip is null ? EditorStrings.Get("Select a clip on the timeline.") :
            $"{EditorStrings.Get(clip.Asset.Kind.ToString())} · {TimelineSurface.FormatTime(clip.LengthMs)}" +
            (surface.TouchEditing ? " · " : "\n") +
            EditorStrings.Format("Source in · {0}", TimelineSurface.FormatTime(clip.InMs));
    }

    private void RefreshPlayhead()
    {
        positionLabel.Text = TimelineSurface.FormatTime(position);
        durationLabel.Text = TimelineSurface.FormatTime(document.DurationMs);
        playhead.Position = position;
        playhead.InvalidateVisual();
        PlayheadChanged?.Invoke();
    }

    private void Zoom(double factor, double? pointerX = null)
    {
        var oldScale = surface.PixelsPerMs;
        if (!double.IsFinite(oldScale) || oldScale <= 0) return;
        var width = scroll.Viewport.Width;
        var left = scroll.Offset.X;
        var playheadX = position * oldScale - left;
        var anchorX = pointerX is double x ? Math.Clamp(x, 0, width) :
            playheadX >= 0 && playheadX <= width ? playheadX : width / 2;
        var anchorTime = (left + anchorX) / oldScale;
        var maxScale = TimelineScale(.640, document.DurationMs);
        var minScale = Math.Min(Math.Min(.0025, maxScale / 16), WholeTimelineScale(width));
        var next = Math.Clamp(oldScale * factor, minScale, maxScale);
        if (next == oldScale) return;
        zoom = next;
        ResizeTimeline();
        scroll.UpdateLayout();
        manualScrollUntil = Environment.TickCount64 + ManualScrollDelay;
        MoveViewport(anchorTime * surface.PixelsPerMs - anchorX);
    }

    private const double TimelineEndPadding = 24;

    private double WholeTimelineScale(double width) =>
        Math.Min(.640, Math.Max(1, width - TimelineEndPadding) / Math.Max(1, document.DurationMs));

    private void FitWholeTimeline()
    {
        if (document.DurationMs == 0 || scroll.Viewport.Width <= TimelineEndPadding) return;
        zoom = WholeTimelineScale(scroll.Viewport.Width);
        ResizeTimeline();
        scroll.UpdateLayout();
        MoveViewport(0);
    }

    private void ResizeTimeline()
    {
        surface.PixelsPerMs = TimelineScale(zoom, document.DurationMs);
        surface.Width = Math.Max(scroll.Viewport.Width, document.DurationMs * surface.PixelsPerMs + TimelineEndPadding);
        UpdateViewport();
    }

    internal static double TimelineScale(double zoom, long durationMs) =>
        Math.Min(zoom, 400000d / Math.Max(1L, durationMs));

    private void UpdateViewport()
    {
        surface.ViewStart = scroll.Offset.X;
        surface.ViewWidth = scroll.Viewport.Width;
        surface.InvalidateVisual();
        playhead.InvalidateVisual();
    }

    private void MoveViewport(double x)
    {
        var limit = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
        positioningView = true;
        try { scroll.Offset = new Vector(Math.Clamp(x, 0, limit), scroll.Offset.Y); }
        finally { positioningView = false; }
        UpdateViewport();
    }

    private void FollowPlayhead()
    {
        var left = scroll.Offset.X;
        var width = scroll.Viewport.Width;
        var x = position * surface.PixelsPerMs;
        if (width > 0 && (x < left || x >= left + width - 2))
            MoveViewport(x - Math.Min(60, width * .08));
    }

    private void SetMessage(string? text)
    {
        var translated = text is null ? null : EditorStrings.Get(text);
        message.Text = translated;
        message.IsVisible = !string.IsNullOrEmpty(text);
        libraryMessage.Text = translated;
        libraryMessage.IsVisible = message.IsVisible;
    }

    private static void SetGlyph(Button button, Geometry data, string label)
    {
        button.Content = new PathIcon { Width = 18, Height = 18, Data = data };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, EditorStrings.Get(label));
    }

    private void SelectTrack(TimelineTrack track, Guid? clip = null)
    {
        selected = clip;
        if (selectedTrack != track)
        {
            selectedTrack = track;
            RefreshHeadings();
        }
        RefreshControls();
    }

    private string TrackLabel(TimelineTrack track)
    {
        var number = document.Tracks.Where(row => row.Kind == track.Kind).TakeWhile(row => row.Id != track.Id).Count() + 1;
        return $"{EditorStrings.Get(track.Kind.ToString())} {number.ToString(EditorStrings.Culture)}";
    }

    private void RefreshHeadings()
    {
        headings.Children.Clear();
        headings.Children.Add(new Border { Height = TimelineSurface.RulerHeight });
        foreach (var track in surface.Rows)
        {
            var video = track.Kind == MediaKind.Video;
            var number = document.Tracks.Where(row => row.Kind == track.Kind).TakeWhile(row => row.Id != track.Id).Count() + 1;
            var name = (video ? "V" : "A") + number;
            var label = EditorTheme.Title(name, 12);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Foreground = track == selectedTrack ? EditorTheme.Accent : EditorTheme.Muted;
            var action = video ? track.Disabled ? "Show track" : "Hide track" :
                track.Disabled ? "Unmute track" : "Mute track";
            var button = EditorStrings.IconButton(action, quiet: true);
            button.Height = 40;
            button.Width = 38;
            button.MinWidth = button.MinHeight = 0;
            button.Padding = new Thickness(0);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Content = EditorIcons.Create(video
                ? track.Disabled ? EditorIcon.Hidden : EditorIcon.Reading
                : track.Disabled ? EditorIcon.Muted : EditorIcon.Narrate);
            button.Foreground = track.Disabled ? EditorTheme.DangerText : EditorTheme.Text;
            Avalonia.Automation.AutomationProperties.SetName(button, $"{EditorStrings.Get(action)} {name}");
            async Task Toggle() => await RunTimelineActionAsync(async () =>
            {
                if (workspace is not { } source) return;
                var cancellation = workspaceLifetime.Token;
                var description = video ? track.Disabled ? "Showed video track" : "Hid video track" :
                    track.Disabled ? "Unmuted audio track" : "Muted audio track";
                await source.EditAsync(doc => doc.SetDisabled(track.Id, !track.Disabled), cancellation, description, name);
                cancellation.ThrowIfCancellationRequested();
                RefreshWorkspace(assetsChanged: false);
            });
            button.Click += async (_, _) => await Toggle();
            Grid.SetColumn(button, 1);
            var header = new Grid
            {
                Height = TimelineSurface.TrackHeight, ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Background = track == selectedTrack ? EditorTheme.Selection : Brushes.Transparent,
                Children = { label, button }
            };
            var toggle = EditorStrings.Menu(action);
            toggle.Click += async (_, _) => await Toggle();
            var delete = EditorStrings.Menu("Delete track");
            delete.Click += (_, _) => RequestTrackRemoval(header, track, name);
            header.ContextMenu = new ContextMenu { ItemsSource = new object[] { toggle, new Separator(), delete } };
            headings.Children.Add(header);
        }
    }

    private void RequestTrackRemoval(Control anchor, TimelineTrack track, string name)
    {
        if (workspace is not { } source) return;
        var cancel = workspaceLifetime.Token;
        var count = document.Clips.Count(c => document.TrackFor(c) == track.Id);
        Task Remove() => RunTimelineActionAsync(async () =>
        {
            cancel.ThrowIfCancellationRequested();
            await source.EditAsync(next =>
            {
                if (ConfirmTrackRemoval && next.Clips.Count(c => next.TrackFor(c) == track.Id) != count)
                    throw new InvalidOperationException(EditorStrings.Get("Track changed. Try again."));
                return next.RemoveTrack(track.Id);
            }, cancel, "Deleted track", name);
            cancel.ThrowIfCancellationRequested();
            RefreshWorkspace(assetsChanged: false);
        });
        if (count == 0 || !ConfirmTrackRemoval) { _ = Remove(); return; }
        var dismiss = EditorStrings.Button("Cancel");
        var delete = EditorStrings.Button("Delete track");
        delete.Foreground = EditorTheme.DangerText;
        var question = EditorTheme.Title(EditorStrings.Format("Delete {0} and all its clips ({1})?", name, count));
        question.TextWrapping = TextWrapping.Wrap;
        var prompt = new Flyout { Content = new StackPanel { MaxWidth = 290, Spacing = 12, Children =
        {
            question, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dismiss, delete } }
        } } };
        dismiss.Click += (_, _) => prompt.Hide();
        delete.Click += async (_, _) => { prompt.Hide(); await Remove(); };
        FlyoutBase.SetAttachedFlyout(anchor, prompt);
        Dispatcher.UIThread.Post(() => { if (!cancel.IsCancellationRequested && TopLevel.GetTopLevel(anchor) is not null) prompt.ShowAt(anchor); });
    }

    private static void Place(Grid grid, Control content, int column)
    {
        Grid.SetColumn(content, column);
        grid.Children.Add(content);
    }

    public void Dispose()
    {
        CancelLibraryMetadata();
        CancelScrub();
        timer.Stop();
        appearanceTimer.Stop();
        if (workspace is not null) workspace.Changed -= OnWorkspaceChanged;
        workspace = null;
        workspaceLifetime.Cancel();
        workspaceLifetime.Dispose();
        ReleaseTransports();
        nativeVideo?.Transport.Dispose();
        (backend as IDisposable)?.Dispose();
        foreach (var preview in previews.Values) preview.Dispose();
        previews.Clear();
        profile?.Dispose();
    }

    private sealed class PlaybackLane(IMediaTransport transport, bool video)
    {
        public IMediaTransport Transport { get; } = transport;
        public bool Video { get; } = video;
        public Image? Still;
        public TimelineClip? Clip;
        public Guid? Unavailable;
        public Guid? PreparedAfter;
    }
}
