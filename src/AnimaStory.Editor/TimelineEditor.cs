using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AnimaStory;

internal sealed class TimelineEditor : IDisposable
{
    private readonly IMediaBackend backend;
    private readonly IMediaTransport video;
    private readonly IMediaTransport audio;
    private readonly ScrollViewer scroll;
    private readonly TimelineSurface surface;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch clock = new();
    private static readonly Geometry PlayIcon = Geometry.Parse("M 5,2 L 14,8 L 5,14 Z");
    private static readonly Geometry PauseIcon = Geometry.Parse("M 4,2 H 7 V 14 H 4 Z M 9,2 H 12 V 14 H 9 Z");
    private static readonly Geometry StartIcon = Geometry.Parse("M 2,3 H 4 V 13 H 2 Z M 13,3 L 6,8 L 13,13 Z");
    private readonly Button play = EditorTheme.Button("Play", primary: true);
    private readonly PathIcon playGlyph = new() { Data = PlayIcon, Width = 17, Height = 17 };
    private readonly Button add = EditorTheme.Button("Import");
    private readonly Button libraryImport = EditorTheme.Button("Import");
    private readonly Button insertAsset = EditorTheme.Button("Add to timeline", primary: true);
    private readonly Button edit = EditorTheme.Button("Clip actions");
    private readonly TextBlock positionLabel = EditorTheme.Label("", 12);
    private readonly ListBox libraryList = new() { Background = Brushes.Transparent };
    private readonly TextBlock libraryEmpty = EditorTheme.Label("No media imported");
    private readonly TextBlock libraryMessage = EditorTheme.Label("");
    private readonly TextBlock message = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock transferMessage = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock emptyPreview = new() { HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    private readonly Dictionary<string, MediaPreview> previews = new(StringComparer.Ordinal);
    private readonly HashSet<string> requestedPreviews = new(StringComparer.Ordinal);
    private readonly MenuItem split = new() { Header = "Split at playhead" };
    private readonly MenuItem trimStart = new() { Header = "Trim start to playhead" };
    private readonly MenuItem trimEnd = new() { Header = "Trim end to playhead" };
    private readonly MenuItem move = new() { Header = "Move start to playhead" };
    private TimelineDocument document = new();
    private CancellationTokenSource workspaceLifetime = new();
    private WorkspaceTimeline? workspace;
    private TimelineClip? activeVideo;
    private TimelineClip? activeAudio;
    private Guid? selected;
    private long position;
    private long clockStart;
    private long clockCheckAfter;
    private double zoom = .080;
    private bool visible = true;
    private bool loading;
    private LibraryItem[] displayedAssets = [];

    public TimelineEditor(IMediaBackend backend, bool compact)
    {
        this.backend = backend;
        video = backend.CreateTransport(video: true);
        audio = backend.CreateTransport(video: false);
        video.Failed += OnPlaybackError;
        audio.Failed += OnPlaybackError;
        surface = new TimelineSurface { Height = TimelineSurface.TotalHeight, Previews = previews };
        Avalonia.Automation.AutomationProperties.SetName(surface, "Timeline ruler and media tracks");
        scroll = new ScrollViewer { Content = surface, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.ScrollChanged += (_, _) => UpdateViewport();
        scroll.SizeChanged += (_, _) => ResizeTimeline();
        surface.Picked += (time, clip) =>
        {
            Activated?.Invoke();
            if (clip is not null) selected = clip.Id;
            Seek(time);
        };

        var viewport = new Grid { ClipToBounds = true, Background = Brushes.Black };
        viewport.Children.Add(emptyPreview);
        if (video.Surface is { } display) viewport.Children.Add(display);
        var transport = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,*"), ColumnSpacing = 5,
            Margin = new Thickness(6, 0, 9, 0) };
        var rewind = EditorTheme.Button("Start");
        SetGlyph(rewind, StartIcon, "Go to start");
        play.Content = playGlyph;
        rewind.Click += (_, _) => { Activated?.Invoke(); Seek(0); };
        Place(transport, rewind, 1);
        Place(transport, play, 2);
        positionLabel.HorizontalAlignment = HorizontalAlignment.Right;
        positionLabel.FontFamily = new FontFamily("monospace");
        positionLabel.FontSize = compact ? 10 : 12;
        Place(transport, positionLabel, 3);
        var preview = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 6, MinHeight = 112 };
        preview.Children.Add(new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(15),
            ClipToBounds = true, Child = viewport });
        Grid.SetRow(transport, 1);
        preview.Children.Add(transport);
        Preview = EditorTheme.Card(preview, compact ? new Thickness(0) : new Thickness(8), radius: 16);

        var remove = new MenuItem { Header = "Remove clip" };
        edit.Flyout = new MenuFlyout { ItemsSource = new[] { split, trimStart, trimEnd, move, remove } };
        split.Click += async (_, _) => await ChangeAsync("Split clip", (copy, id) => copy.Split(id, position)?.Id);
        trimStart.Click += async (_, _) => await ChangeAsync("Trimmed clip start", (copy, id) => copy.TrimStart(id, position) ? id : null);
        trimEnd.Click += async (_, _) => await ChangeAsync("Trimmed clip end", (copy, id) => copy.TrimEnd(id, position) ? id : null);
        move.Click += async (_, _) => await ChangeAsync("Moved clip", (copy, id) => copy.Move(id, position) ? id : null);
        remove.Click += async (_, _) => await ChangeAsync("Removed clip", (copy, id) => copy.Remove(id) ? id : null);
        add.Click += PickFiles;
        libraryImport.Click += PickFiles;
        play.Click += (_, _) => { Activated?.Invoke(); TogglePlayback(); };
        timer.Tick += (_, _) => Tick();

        var zoomOut = EditorTheme.Button("−");
        var zoomIn = EditorTheme.Button("+");
        Avalonia.Automation.AutomationProperties.SetName(zoomOut, "Zoom out");
        Avalonia.Automation.AutomationProperties.SetName(zoomIn, "Zoom in");
        zoomOut.Click += (_, _) => Zoom(0.5);
        zoomIn.Click += (_, _) => Zoom(2);
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 5 };
        Place(tools, add, 0);
        Place(tools, edit, 1);
        Place(tools, zoomOut, 2);
        Place(tools, zoomIn, 3);

        var lanes = new Grid { ColumnDefinitions = new ColumnDefinitions("51,*"), ClipToBounds = true };
        var headings = new Grid { RowDefinitions = new RowDefinitions("32,63,49"), Height = TimelineSurface.TotalHeight,
            VerticalAlignment = VerticalAlignment.Top, Background = EditorTheme.Surface };
        AddTrackLabel(headings, "Video", 1);
        AddTrackLabel(headings, "Audio", 2);
        Place(lanes, headings, 0);
        Place(lanes, scroll, 1);
        var tracksBody = new StackPanel { Spacing = 6 };
        if (!compact) tracksBody.Children.Add(tools);
        tracksBody.Children.Add(new Border { ClipToBounds = true, CornerRadius = new CornerRadius(7), Child = lanes });
        if (compact) tracksBody.Children.Add(tools);
        tracksBody.Children.Add(transferMessage);
        tracksBody.Children.Add(message);
        Tracks = EditorTheme.Card(tracksBody, new Thickness(8), radius: 12);

        libraryList.ItemTemplate = new FuncDataTemplate<LibraryItem>((item, _) => item is null ? null : BuildLibraryItem(item));
        ScrollViewer.SetHorizontalScrollBarVisibility(libraryList, ScrollBarVisibility.Disabled);
        insertAsset.IsVisible = insertAsset.IsEnabled = false;
        libraryList.SelectionChanged += (_, _) => insertAsset.IsEnabled = libraryList.SelectedItem is LibraryItem;
        insertAsset.Click += async (_, _) => await InsertAssetAsync();
        libraryMessage.TextWrapping = TextWrapping.Wrap;
        libraryMessage.IsVisible = false;
        libraryEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        libraryEmpty.VerticalAlignment = VerticalAlignment.Center;
        var libraryHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Place(libraryHeader, EditorTheme.Title("Project media"), 0);
        Place(libraryHeader, libraryImport, 1);
        var libraryContent = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), RowSpacing = 6 };
        libraryContent.Children.Add(libraryHeader);
        Grid.SetRow(libraryList, 1);
        Grid.SetRow(libraryEmpty, 1);
        Grid.SetRow(insertAsset, 2);
        Grid.SetRow(libraryMessage, 3);
        libraryContent.Children.Add(libraryList);
        libraryContent.Children.Add(libraryEmpty);
        libraryContent.Children.Add(insertAsset);
        libraryContent.Children.Add(libraryMessage);
        Library = EditorTheme.Card(libraryContent, new Thickness(10));
        SetWorkspace(null);
    }

    public Control Preview { get; }
    public Control Tracks { get; }
    public Control Library { get; }
    public event Action? Activated;

    public void SetWorkspace(WorkspaceTimeline? next)
    {
        Pause();
        if (workspace is not null) workspace.Changed -= OnWorkspaceChanged;
        workspaceLifetime.Cancel();
        workspaceLifetime.Dispose();
        workspaceLifetime = new CancellationTokenSource();
        ReleaseTransports();
        foreach (var preview in previews.Values) preview.Dispose();
        previews.Clear();
        requestedPreviews.Clear();
        workspace = next;
        document = new TimelineDocument();
        selected = null;
        position = 0;
        scroll.Offset = default;
        SetMessage(null);
        loading = false;
        if (workspace is not null) workspace.Changed += OnWorkspaceChanged;
        RefreshWorkspace(assetsChanged: true);
    }

    private void OnWorkspaceChanged() => Dispatcher.UIThread.Post(() => RefreshWorkspace(assetsChanged: true));

    private void RefreshWorkspace(bool assetsChanged)
    {
        var current = workspace?.Snapshot() ?? new TimelineDocument();
        var editsChanged = !document.Clips.SequenceEqual(current.Clips);
        document = current;
        var transfer = workspace?.TransferStatus;
        transferMessage.Text = transfer;
        transferMessage.IsVisible = !string.IsNullOrEmpty(transfer);
        if (editsChanged || assetsChanged)
        {
            if (position > document.DurationMs) Seek(document.DurationMs);
            if (workspace is { } source)
            {
                var additions = source.Assets()
                    .Where(asset => source.HasAsset(asset) && requestedPreviews.Add(asset.FileName)).ToArray();
                if (additions.Length > 0) _ = LoadPreviewsAsync(source, additions, workspaceLifetime.Token);
                // A downloaded source can arrive after the playhead has entered its clip.
                if (activeVideo is { } v && v.Id == unavailableVideo && source.HasAsset(v.Asset)) activeVideo = null;
                if (activeAudio is { } a && a.Id == unavailableAudio && source.HasAsset(a.Asset)) activeAudio = null;
            }
            RefreshTimeline();
            RefreshLibrary();
            RefreshPlayback(seek: editsChanged);
        }
    }

    private void RefreshLibrary()
    {
        var items = workspace is { } source ? source.Assets().Select(asset => new LibraryItem(asset, source.HasAsset(asset),
            previews.GetValueOrDefault(asset.FileName)?.Frames.FirstOrDefault())).ToArray() : [];
        if (displayedAssets.SequenceEqual(items)) return;
        displayedAssets = items;
        var selectedFile = (libraryList.SelectedItem as LibraryItem)?.Asset.FileName;
        libraryList.ItemsSource = items;
        libraryList.SelectedItem = items.FirstOrDefault(item => item.Asset.FileName == selectedFile);
        libraryEmpty.IsVisible = items.Length == 0;
        insertAsset.IsVisible = items.Length > 0;
        insertAsset.IsEnabled = libraryList.SelectedItem is LibraryItem;
    }

    private static Control BuildLibraryItem(LibraryItem item)
    {
        var asset = item.Asset;
        var name = EditorTheme.Title(asset.Name, 13);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var duration = EditorTheme.Label($"{asset.Kind} · {TimelineSurface.FormatTime(asset.DurationMs, false)}" +
            (item.Available ? "" : " · Waiting for file"), 11);
        var thumb = new Border { Background = EditorTheme.Surface, Width = 58, Height = 36, CornerRadius = new CornerRadius(5),
            ClipToBounds = true, Child = item.Thumbnail is { } frame ? new Image { Source = frame, Stretch = Stretch.UniformToFill } :
                new TextBlock { Text = asset.Kind == MediaKind.Audio ? "Audio" : "Video", FontSize = 10, Foreground = EditorTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("58,*"), ColumnSpacing = 9 };
        Place(row, thumb, 0);
        Place(row, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3, Children = { name, duration } }, 1);
        return row;
    }

    private async Task InsertAssetAsync()
    {
        if (workspace is not { } target || libraryList.SelectedItem is not LibraryItem item) return;
        var cancel = workspaceLifetime.Token;
        try
        {
            var clip = await target.EditAsync(timeline => timeline.Append(item.Asset), cancel, "Placed clip", item.Asset.Name);
            if (cancel.IsCancellationRequested) return;
            selected = clip.Id;
            RefreshWorkspace(assetsChanged: false);
            Seek(clip.StartMs);
            SetMessage("Added to timeline");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) { SetMessage(error.Message); }
    }

    public void SetVisible(bool value)
    {
        visible = value;
        if (!value)
        {
            if (video.Surface is { } display) display.IsVisible = false;
            Pause();
            ReleaseTransports();
        }
        else RefreshPlayback(seek: true);
    }

    private async void PickFiles(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (workspace is not { } target || sender is not Control origin || TopLevel.GetTopLevel(origin)?.StorageProvider is not { CanOpen: true } picker) return;
        var cancellation = workspaceLifetime.Token;
        loading = true;
        RefreshControls();
        string? failure = null;
        try
        {
            var files = await picker.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import video or audio",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Video and audio")
                { MimeTypes = ["video/*", "audio/*"], Patterns = ["*.mp4", "*.webm", "*.mov", "*.mkv", "*.wav", "*.mp3", "*.m4a", "*.flac", "*.ogg", "*.aac", "*.avi", "*.opus", "*.m4v", "*.3gp"] }]
            });
            if (files.Count > 0) SetMessage("Importing media…");
            foreach (var file in files)
            {
                using (file)
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        await using var input = await file.OpenReadAsync();
                        var clip = await target.ImportAsync(input, file.Name, backend.ProbeAsync, cancellation);
                        cancellation.ThrowIfCancellationRequested();
                        selected = clip.Id;
                        Pause();
                        RefreshWorkspace(assetsChanged: true);
                        Seek(clip.StartMs);
                    }
                    catch (Exception error) when (!cancellation.IsCancellationRequested)
                    {
                        failure = $"Could not import {file.Name}. {error.Message}";
                    }
                }
            }
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested) { failure = error.Message; }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (!cancellation.IsCancellationRequested)
            {
                loading = false;
                if (failure is not null || message.Text == "Importing media…") SetMessage(failure);
                RefreshControls();
            }
        }
    }

    private async Task LoadPreviewsAsync(WorkspaceTimeline source, IReadOnlyList<MediaAsset> assets, CancellationToken workspaceToken)
    {
        foreach (var asset in assets)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(workspaceToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            try
            {
                var preview = await backend.AnalyzeAsync(source.AssetPath(asset), asset, timeout.Token);
                if (workspaceToken.IsCancellationRequested || !previews.TryAdd(asset.FileName, preview)) preview.Dispose();
                if (workspaceToken.IsCancellationRequested) return;
                surface.InvalidateVisual();
                RefreshLibrary();
            }
            catch (Exception) when (workspaceToken.IsCancellationRequested) { return; }
            catch (Exception error) { SetMessage($"Preview data unavailable for {asset.Name}. {error.Message}"); }
        }
    }

    private async Task ChangeAsync(string action, Func<TimelineDocument, Guid, Guid?> apply)
    {
        if (selected is not Guid id || workspace is not { } current) return;
        Activated?.Invoke();
        var cancel = workspaceLifetime.Token;
        try
        {
            var detail = document.Clips.FirstOrDefault(clip => clip.Id == id)?.Asset.Name;
            var updated = await current.EditAsync(next => apply(next, id), cancel, action, detail);
            if (cancel.IsCancellationRequested) return;
            if (updated is not Guid result)
            {
                SetMessage("Choose an open range on the same lane.");
                return;
            }
            SetMessage(null);
            selected = result;
            Pause();
            RefreshWorkspace(assetsChanged: false);
            Seek(Math.Min(position, document.DurationMs));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) { SetMessage(error.Message); }
    }

    private void TogglePlayback()
    {
        if (clock.IsRunning) { Pause(); return; }
        if (document.DurationMs == 0) return;
        if (position == document.DurationMs) Seek(0);
        clockStart = position;
        clock.Restart();
        clockCheckAfter = 0;
        SetPlaying(true);
        timer.Start();
        RefreshControls();
    }

    private void Pause()
    {
        clock.Reset();
        timer.Stop();
        SetPlaying(false);
        RefreshControls();
    }

    private void Tick()
    {
        var elapsed = clock.ElapsedMilliseconds;
        var estimate = clockStart + elapsed;
        var clip = activeVideo ?? activeAudio;
        long? observed = activeVideo is null ? audio.PlaybackPositionMs : video.PlaybackPositionMs;
        if (clip is not null && observed is long source && source >= clip.InMs && source <= clip.InMs + clip.LengthMs &&
            elapsed >= clockCheckAfter)
        {
            var actual = clip.StartMs + source - clip.InMs;
            if (actual >= position - 100 && actual <= estimate + 200)
            {
                estimate = Math.Max(position, actual);
                clockStart = estimate - elapsed;
            }
        }
        position = Math.Min(document.DurationMs, estimate);
        if (position >= document.DurationMs) Pause();
        RefreshPlayback(seek: !clock.IsRunning);
        RefreshControls();
        FollowPlayhead();
    }

    private void Seek(long next)
    {
        position = Math.Clamp(next, 0, document.DurationMs);
        if (clock.IsRunning)
        {
            clockStart = position;
            clock.Restart();
            clockCheckAfter = 140;
        }
        RefreshPlayback(seek: true);
        RefreshControls();
        FollowPlayhead();
    }

    private void RefreshPlayback(bool seek)
    {
        if (!visible) return;
        var time = position == document.DurationMs ? Math.Max(0, position - 1) : position;
        UpdateTransport(video, ref activeVideo, ref unavailableVideo, document.At(MediaKind.Video, time), time, seek);
        UpdateTransport(audio, ref activeAudio, ref unavailableAudio, document.At(MediaKind.Audio, time), time, seek);
        var hasVideo = activeVideo is not null && unavailableVideo is null;
        if (video.Surface is { } display) display.IsVisible = hasVideo;
        emptyPreview.IsVisible = !hasVideo;
        if (!hasVideo) emptyPreview.Text = activeVideo is not null ? "Waiting for video file" :
            document.DurationMs == 0 ? "Import video or audio to begin" : "No video at the playhead";
    }

    private Guid? unavailableVideo;
    private Guid? unavailableAudio;

    private void UpdateTransport(IMediaTransport transport, ref TimelineClip? current, ref Guid? unavailable, TimelineClip? next, long time, bool seek)
    {
        if (current == next)
        {
            if (seek && next is not null && unavailable is null) transport.Seek(next.SourceTime(time));
            return;
        }
        // A split still references the same decoder while playback runs through contiguous source time.
        var contiguous = !seek && current is not null && next is not null && current.Asset == next.Asset &&
            current.EndMs == next.StartMs && current.InMs + current.LengthMs == next.InMs;
        current = next;
        if (contiguous) return;
        unavailable = null;
        if (next is not null && workspace is { } source && source.HasAsset(next.Asset))
            transport.Open(source.AssetPath(next.Asset), next.SourceTime(time), clock.IsRunning);
        else transport.Clear();
        if (next is not null && workspace?.HasAsset(next.Asset) != true) unavailable = next.Id;
    }

    public void StopPlayback() => Pause();

    private void SetPlaying(bool playing)
    {
        video.SetPlaying(playing);
        audio.SetPlaying(playing);
    }

    private void ReleaseTransports()
    {
        activeVideo = activeAudio = null;
        unavailableVideo = unavailableAudio = null;
        video.Clear();
        audio.Clear();
    }

    private void OnPlaybackError(string detail)
    {
        Pause();
        SetMessage(detail);
    }

    private void RefreshTimeline()
    {
        surface.Document = document;
        ResizeTimeline();
        RefreshControls();
    }

    private void RefreshControls()
    {
        var clip = document.Clips.FirstOrDefault(clip => clip.Id == selected);
        var inside = clip is not null && position > clip.StartMs && position < clip.EndMs;
        split.IsEnabled = trimStart.IsEnabled = trimEnd.IsEnabled = inside;
        move.IsEnabled = clip is not null && clip.StartMs != position;
        edit.IsEnabled = clip is not null;
        add.IsEnabled = libraryImport.IsEnabled = workspace is not null && !loading;
        play.IsEnabled = document.DurationMs > 0;
        var label = clock.IsRunning ? "Pause" : "Play";
        if (playGlyph.Data != (clock.IsRunning ? PauseIcon : PlayIcon)) playGlyph.Data = clock.IsRunning ? PauseIcon : PlayIcon;
        if (Avalonia.Automation.AutomationProperties.GetName(play) != label)
        {
            Avalonia.Automation.AutomationProperties.SetName(play, label);
            ToolTip.SetTip(play, label);
        }
        positionLabel.Text = $"{TimelineSurface.FormatTime(position)} / {TimelineSurface.FormatTime(document.DurationMs)}";
        surface.Position = position;
        surface.Selection = selected;
        surface.InvalidateVisual();
    }

    private void Zoom(double factor)
    {
        zoom = Math.Clamp(zoom * factor, .0025, .640);
        ResizeTimeline();
        Dispatcher.UIThread.Post(FollowPlayhead, DispatcherPriority.Background);
    }

    private void ResizeTimeline()
    {
        surface.PixelsPerMs = Math.Min(zoom, 400000 / Math.Max(1L, document.DurationMs));
        surface.Width = Math.Max(scroll.Viewport.Width, document.DurationMs * surface.PixelsPerMs + 24);
        UpdateViewport();
    }

    private void UpdateViewport()
    {
        surface.ViewStart = scroll.Offset.X;
        surface.ViewWidth = scroll.Viewport.Width;
        surface.InvalidateVisual();
    }

    private void FollowPlayhead()
    {
        var left = scroll.Offset.X;
        var width = scroll.Viewport.Width;
        var x = position * surface.PixelsPerMs;
        if (width > 0 && (x < left || x > left + width - 18))
            scroll.Offset = new Vector(Math.Max(0, x - width * .25), 0);
    }

    private void SetMessage(string? text)
    {
        message.Text = text;
        message.IsVisible = !string.IsNullOrEmpty(text);
        libraryMessage.Text = text;
        libraryMessage.IsVisible = message.IsVisible;
    }

    private static void SetGlyph(Button button, Geometry data, string label)
    {
        button.Content = new PathIcon { Width = 16, Height = 16, Data = data };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
    }

    private static void AddTrackLabel(Grid grid, string label, int row)
    {
        var text = new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(text, row);
        grid.Children.Add(text);
    }

    private static void Place(Grid grid, Control content, int column)
    {
        Grid.SetColumn(content, column);
        grid.Children.Add(content);
    }

    public void Dispose()
    {
        timer.Stop();
        if (workspace is not null) workspace.Changed -= OnWorkspaceChanged;
        workspace = null;
        workspaceLifetime.Cancel();
        workspaceLifetime.Dispose();
        video.Dispose();
        audio.Dispose();
        foreach (var preview in previews.Values) preview.Dispose();
        previews.Clear();
    }

    private sealed record LibraryItem(MediaAsset Asset, bool Available, Avalonia.Media.Imaging.Bitmap? Thumbnail)
    {
        public override string ToString() => Asset.Name;
    }
}
