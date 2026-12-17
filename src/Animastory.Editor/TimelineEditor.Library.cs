using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly TextBox librarySearch = new();
    private readonly ComboBox librarySort = new() { MinWidth = 88, MaxWidth = 130, SelectedIndex = 0 };
    private readonly TextBlock libraryDetails = EditorTheme.Label("");
    private readonly TextBlock libraryTechnical = EditorTheme.Label("", 11);
    private readonly Dictionary<(string Path, MediaKind Kind, bool Still), MediaSourceMetadata?> libraryMetadata = [];
    private CancellationTokenSource? libraryMetadataRequest;
    private (string Path, MediaKind Kind, bool Still)? libraryMetadataPending;
    private readonly Grid libraryFooter = new() { Height = 27, Margin = new Thickness(7, 0), ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
    private readonly Dictionary<string, LibraryCard> libraryCards = new(StringComparer.Ordinal);
    private bool libraryRefreshing;
    private int libraryTotal = -1;
    internal event Action<MediaAsset, string, Control>? SourcePreviewRequested;

    private Control BuildLibrary(bool compact)
    {
        EditorStrings.Bind(librarySearch, TextBox.PlaceholderTextProperty, "Search media");
        Avalonia.Automation.AutomationProperties.SetName(librarySearch, "Search media");
        librarySearch.TextChanged += (_, _) => RefreshLibrary(force: true);
        librarySort.SelectionChanged += (_, _) => RefreshLibrary(force: true);
        libraryList.SelectionMode = SelectionMode.Multiple;
        libraryList.Focusable = true;
        libraryList.Classes.Add("assets");
        libraryList.Padding = libraryList.BorderThickness = new Thickness(0);
        libraryList.ItemTemplate = new FuncDataTemplate<LibraryItem>((item, _) => item is null ? null : BuildLibraryItem(item, compact));
        ScrollViewer.SetHorizontalScrollBarVisibility(libraryList, ScrollBarVisibility.Disabled);
        libraryList.SelectionChanged += (_, _) => UpdateLibrarySelection();
        libraryMessage.TextWrapping = TextWrapping.Wrap;
        libraryDetails.TextWrapping = TextWrapping.NoWrap;
        libraryDetails.TextTrimming = TextTrimming.CharacterEllipsis;
        libraryTechnical.TextTrimming = TextTrimming.CharacterEllipsis;
        Place(libraryFooter, libraryDetails, 0);
        Place(libraryFooter, libraryTechnical, 1);
        libraryFooter.SizeChanged += (_, e) => libraryTechnical.MaxWidth = e.NewSize.Width * .52;
        libraryMessage.IsVisible = false;
        libraryEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        libraryEmpty.VerticalAlignment = VerticalAlignment.Center;
        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 4, Margin = new Thickness(4) };
        Place(filters, ExpandLibrary, 3);
        Place(filters, librarySearch, 0);
        Place(filters, librarySort, 1);
        Place(filters, libraryImport, 2);
        libraryImport.MinHeight = 34;
        libraryImport.Padding = new Thickness(9, 0);
        filters.SizeChanged += (_, e) =>
        {
            librarySort.IsVisible = e.NewSize.Width >= 370;
            libraryImport.IsVisible = e.NewSize.Width >= 190;
        };
        var body = new Grid { Children = { libraryList, libraryEmpty } };
        EnableLibraryGestures(body, compact);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Children = { filters, body, libraryFooter, libraryMessage } };
        Grid.SetRow(body, 1);
        Grid.SetRow(libraryFooter, 2);
        Grid.SetRow(libraryMessage, 3);
        LocalizeLibrary();
        var card = EditorTheme.Card(content, radius: 0);
        DragDrop.SetAllowDrop(card, true);
        DragDrop.AddDragOverHandler(card, (_, e) =>
        {
            e.DragEffects = workspace is not null && !loading && e.DataTransfer.Contains(DataFormat.File)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(card, async (_, e) =>
        {
            e.Handled = true;
            if (workspace is not { } source || loading || !e.DataTransfer.Contains(DataFormat.File)) return;
            var files = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToArray() ?? [];
            if (files.Length == 0) return;
            var cancellation = workspaceLifetime.Token;
            loading = true;
            RefreshControls();
            string? failure = null;
            try
            {
                failure = await ImportFilesAsync(source, ImportFiles(files), placeOnTimeline: false, cancellation);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { failure = error.Message; }
            finally
            {
                foreach (var file in files) file.Dispose();
                if (!cancellation.IsCancellationRequested) { loading = false; SetMessage(failure); RefreshControls(); }
            }
        });
        return card;
    }

    private void LocalizeLibrary()
    {
        var selectedSort = Math.Max(0, librarySort.SelectedIndex);
        libraryRefreshing = true;
        librarySort.ItemsSource = new[] { EditorStrings.Get("Name"), EditorStrings.Get("Duration"), EditorStrings.Get("Type") };
        librarySort.SelectedIndex = selectedSort;
        libraryRefreshing = false;
        RefreshLibrary(force: true);
    }

    private void RefreshLibrary(bool force = false)
    {
        if (libraryRefreshing) return;
        var query = librarySearch.Text?.Trim() ?? "";
        var all = workspace is { } source ? source.Assets().Select(asset => new LibraryItem(asset, source.HasAsset(asset))).ToArray() : [];
        var filtered = all.Where(item => item.Asset.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        var items = (librarySort.SelectedIndex switch
        {
            1 => filtered.OrderBy(item => item.Asset.DurationMs).ThenBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => filtered.OrderBy(item => item.Asset.Kind).ThenBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => filtered.OrderBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase)
        }).ToArray();
        var changed = force || libraryTotal != all.Length || !displayedAssets.SequenceEqual(items);
        if (changed)
        {
            libraryTotal = all.Length;
            var selectedFiles = SelectedMedia().Select(asset => asset.FileName).ToHashSet();
            displayedAssets = items;
            selectionAnchor = -1;
            CancelLibraryGesture();
            libraryCards.Clear();
            libraryList.ItemsSource = items;
            foreach (var entry in items.Where(i => selectedFiles.Contains(i.Asset.FileName))) libraryList.SelectedItems!.Add(entry);
        }
        if (!changed) return;
        libraryEmpty.Text = EditorStrings.Get(all.Length == 0 ? "No media imported" : "No matching media");
        libraryEmpty.IsVisible = items.Length == 0;
        UpdateLibrarySelection();
    }

    private static string LibraryKind(MediaAsset asset) => asset.IsStill
        ? Path.GetExtension(asset.Name).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "PNG" : "JPEG"
        : EditorStrings.Get(asset.Kind.ToString());

    private void UpdateLibrarySelection()
    {
        var item = libraryList.SelectedItem as LibraryItem;
        libraryFooter.IsVisible = libraryTotal > 0;
        var files = SelectedMedia().Select(asset => asset.FileName).ToHashSet();
        foreach (var (name, card) in libraryCards) card.SetSelected(files.Contains(name), files.Count == 1);
        if (item is null || files.Count > 1)
        {
            CancelLibraryMetadata();
            libraryDetails.Text = $"{EditorStrings.Get("Project media")}   ·   {displayedAssets.Length} / {libraryTotal}";
            libraryTechnical.Text = files.Count > 1 ? EditorStrings.Format("{0} selected", files.Count) : "";
            ToolTip.SetTip(libraryFooter, null);
            return;
        }
        var size = "";
        string? path = null;
        if (item.Available && workspace is { } source)
        {
            path = source.AssetPath(item.Asset);
            try { size = $" · {new FileInfo(path).Length / 1048576d:0.##} MiB"; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        libraryDetails.Text = $"{item.Asset.Name} · {LibraryKind(item.Asset)} · {TimelineSurface.FormatTime(item.Asset.DurationMs, false)}{size}" +
            (item.Available ? "" : " · " + EditorStrings.Get("Waiting for file"));
        var key = path is null ? ((string Path, MediaKind Kind, bool Still)?)null : (path, item.Asset.Kind, item.Asset.IsStill);
        if (libraryMetadataPending != key) CancelLibraryMetadata();
        MediaSourceMetadata? metadata = null;
        if (key is { } selectedKey && !libraryMetadata.TryGetValue(selectedKey, out metadata) &&
            libraryMetadataPending != selectedKey && backend is IMediaSourceMetadataBackend provider)
        {
            var request = CancellationTokenSource.CreateLinkedTokenSource(workspaceLifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(10));
            libraryMetadataRequest = request;
            libraryMetadataPending = selectedKey;
            _ = LoadLibraryMetadataAsync(provider, selectedKey, item.Asset, request);
        }
        var fields = new List<string>();
        if (metadata is { Width: > 0, Height: > 0 }) fields.Add($"{metadata.Width} × {metadata.Height}");
        if (!item.Asset.IsStill && metadata?.FramesPerSecond is > 0 and var fps) fields.Add($"{fps:0.##} fps");
        if (!string.IsNullOrWhiteSpace(metadata?.Codec) && !item.Asset.IsStill) fields.Add(metadata.Codec.ToUpperInvariant());
        if (metadata?.SampleRate is > 0 and var sampleRate) fields.Add($"{sampleRate / 1000d:0.###} kHz");
        if (metadata?.Channels is > 0 and var channels) fields.Add($"{channels} ch");
        if (item.Asset.Kind == MediaKind.Video && !item.Asset.IsStill)
            fields.Add(EditorStrings.Get("Audio") + ": " + (item.Asset.HasAudio ? "✓" : "—"));
        libraryTechnical.Text = string.Join(" · ", fields);
        ToolTip.SetTip(libraryFooter, libraryDetails.Text + (fields.Count == 0 ? "" : "\n" + libraryTechnical.Text));
    }

    private void CancelLibraryMetadata()
    {
        var request = libraryMetadataRequest;
        libraryMetadataRequest = null;
        libraryMetadataPending = null;
        request?.Cancel();
    }

    private async Task LoadLibraryMetadataAsync(IMediaSourceMetadataBackend provider,
        (string Path, MediaKind Kind, bool Still) key, MediaAsset asset, CancellationTokenSource request)
    {
        using (request)
        {
            MediaSourceMetadata? metadata = null;
            try
            {
                await Task.Yield();
                request.Token.ThrowIfCancellationRequested();
                metadata = await provider.ReadSourceMetadataAsync(key.Path, asset, request.Token);
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException or
                System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or
                System.Text.Json.JsonException or FormatException or UnauthorizedAccessException)
            {
                // Source details are optional. Keep the known library fields on probe failure.
            }
            if (libraryMetadataRequest != request) return;
            libraryMetadataRequest = null;
            libraryMetadataPending = null;
            if (request.IsCancellationRequested) return;
            if (libraryMetadata.Count >= 128) libraryMetadata.Clear();
            libraryMetadata[key] = metadata;
            UpdateLibrarySelection();
        }
    }

    private Control BuildLibraryItem(LibraryItem item, bool compact)
    {
        var card = new LibraryCard(item, compact);
        card.PreviewSource.Click += (_, _) =>
        {
            if (workspace is { } current && current.HasAsset(item.Asset) && libraryList.SelectedItems!.Count == 1)
                SourcePreviewRequested?.Invoke(item.Asset, current.AssetPath(item.Asset), card.PreviewSource);
        };
        if (item.Available && item.Asset is { Kind: MediaKind.Video, IsStill: false } &&
            backend is IMediaScrubBackend reader && workspace is { } source)
        {
            var path = source.AssetPath(item.Asset);
            card.ReadFrame = (time, token) => reader.ReadThumbnailAsync(path, time, token);
            card.WorkspaceToken = workspaceLifetime.Token;
        }
        libraryCards[item.Asset.FileName] = card;
        card.SetPreview(previews.GetValueOrDefault(item.Asset.FileName));
        card.SetSelected(libraryList.SelectedItems!.Contains(item), libraryList.SelectedItems.Count == 1);
        return card;
    }

    private sealed class LibraryCard : Border
    {
        private readonly Image image = new() { Stretch = Stretch.UniformToFill };
        private readonly LibraryWaveform waveform = new();
        private readonly Border marker = new() { Background = Brushes.White, Width = 2, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch, IsVisible = false, IsHitTestVisible = false };
        private readonly MediaAsset asset;
        private readonly bool available;
        public Button PreviewSource { get; } = EditorTheme.Button("", quiet: true);
        private MediaPreview? preview;
        public Func<long, CancellationToken, Task<Bitmap?>>? ReadFrame { get; set; }
        public CancellationToken WorkspaceToken { get; set; }
        private CancellationTokenSource? scrub;
        private Bitmap? precise;
        private bool selected;
        private static readonly IBrush SelectedBorder = Brush.Parse("#8AB5E2");
        private static readonly IBrush CardBackground = Brush.Parse("#25282B");

        public LibraryCard(LibraryItem item, bool compact)
        {
            asset = item.Asset;
            available = item.Available;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            Padding = new Thickness(14, 2, 8, 2);
            Background = CardBackground;
            BorderThickness = new Thickness(1);
            BorderBrush = Brushes.Transparent;
            var thumb = new Grid { Background = EditorTheme.Canvas, Width = 72, Height = 40, ClipToBounds = true };
            Avalonia.Automation.AutomationProperties.SetName(thumb, "Media thumbnail");
            Avalonia.Automation.AutomationProperties.SetName(marker, "Video hover position");
            thumb.Children.Add(image);
            thumb.Children.Add(waveform);
            thumb.Children.Add(marker);
            thumb.PointerMoved += (_, args) =>
            {
                if (asset.IsStill || asset.Kind != MediaKind.Video || thumb.Bounds.Width <= 0) return;
                var fraction = Math.Clamp(args.GetPosition(thumb).X / thumb.Bounds.Width, 0, 0.999999);
                CancelScrub();
                if (preview is { Frames.Count: > 0 })
                    image.Source = preview.Frames[(int)(fraction * preview.Frames.Count)];
                marker.Margin = new Thickness(Math.Min(thumb.Bounds.Width - 2, fraction * thumb.Bounds.Width), 0, 0, 0);
                marker.IsVisible = true;
                if (ReadFrame is not null && !WorkspaceToken.IsCancellationRequested)
                    _ = RefineAsync((long)(fraction * asset.DurationMs), ReadFrame);
            };
            thumb.PointerExited += (_, _) => CancelScrub();
            DetachedFromVisualTree += (_, _) => CancelScrub();
            var name = EditorTheme.Title(asset.Name, 12);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var detail = EditorTheme.Label($"{LibraryKind(asset)}  ·  {TimelineSurface.FormatTime(asset.DurationMs)}", 11);
            detail.Foreground = Brush.Parse("#C0CAD2");
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            Place(line, thumb, 0);
            Place(line, name, 1);
            Place(line, detail, 2);
            PreviewSource.Content = EditorIcons.Create(EditorIcon.Play);
            PreviewSource.MinHeight = PreviewSource.MinWidth = compact ? 44 : 32;
            PreviewSource.Padding = new Thickness(0);
            PreviewSource.IsVisible = false;
            EditorStrings.Bind(PreviewSource, ToolTip.TipProperty, "Preview source");
            EditorStrings.Bind(PreviewSource, Avalonia.Automation.AutomationProperties.NameProperty, "Preview source");
            Place(line, PreviewSource, 3);
            line.SizeChanged += (_, e) => detail.IsVisible = e.NewSize.Width >= 300;
            Child = line;
            ToolTip.SetTip(this, asset.Name);
        }

        private void CancelScrub()
        {
            var request = scrub;
            scrub = null;
            request?.Cancel();
            image.Source = preview?.Frames.FirstOrDefault();
            precise?.Dispose();
            precise = null;
            marker.IsVisible = false;
        }

        private async Task RefineAsync(long time, Func<long, CancellationToken, Task<Bitmap?>> read)
        {
            // While moving, display the nearest cached thumbnail immediately. A resting
            // pointer requests a single accurate frame, independent of the playback decoder.
            using var request = CancellationTokenSource.CreateLinkedTokenSource(WorkspaceToken);
            scrub = request;
            try
            {
                await Task.Delay(130, request.Token);
                request.CancelAfter(TimeSpan.FromSeconds(4));
                var frame = await read(time, request.Token);
                if (frame is null) return;
                if (request != scrub || request.IsCancellationRequested) { frame.Dispose(); return; }
                image.Source = precise = frame;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or InvalidDataException or
                InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                // A missing frame leaves the cached approximation in place.
            }
            finally { if (request == scrub) scrub = null; }
        }

        public void SetSelected(bool value, bool single)
        {
            PreviewSource.IsVisible = value && single && available;
            if (selected == value) return;
            selected = value;
            BorderBrush = value ? SelectedBorder : Brushes.Transparent;
            Background = value ? EditorTheme.AccentSurface : CardBackground;
        }
        public void SetPreview(MediaPreview? value)
        {
            if (ReferenceEquals(preview, value)) return;
            preview = value;
            if (precise is null) image.Source = value?.Frames.FirstOrDefault();
            waveform.Peaks = asset.Kind == MediaKind.Audio ? value?.Peaks : null;
        }
    }

    private sealed class LibraryWaveform : Control
    {
        private float[]? peaks;
        public float[]? Peaks { set { peaks = value; InvalidateVisual(); } }
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (peaks is not { Length: > 0 } data) return;
            var max = data.Max(value => Math.Abs(value));
            if (max <= 0) return;
            const int bars = 48;
            var step = Bounds.Width / bars;
            var pen = new Pen(EditorTheme.Accent, Math.Max(1, step - 1));
            for (var index = 0; index < bars; index++)
            {
                var from = index * data.Length / bars;
                var to = Math.Max(from + 1, (index + 1) * data.Length / bars);
                var peak = 0f;
                for (var n = from; n < Math.Min(to, data.Length); n++) peak = Math.Max(peak, Math.Abs(data[n]));
                var height = Math.Max(1, peak / max * (Bounds.Height * 0.38));
                var x = (index + 0.5) * step;
                context.DrawLine(pen, new Point(x, Bounds.Height / 2 - height), new Point(x, Bounds.Height / 2 + height));
            }
        }
    }

    private sealed record LibraryItem(MediaAsset Asset, bool Available)
    {
        public override string ToString() => Asset.Name;
    }

}
