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
    private readonly ComboBox librarySort = new() { MinWidth = 115, SelectedIndex = 0 };
    private readonly TextBlock libraryDetails = EditorTheme.Label("");
    private readonly TextBlock libraryTechnical = EditorTheme.Label("", 11);
    private readonly Dictionary<(string Path, MediaKind Kind, bool Still), MediaSourceMetadata?> libraryMetadata = [];
    private CancellationTokenSource? libraryMetadataRequest;
    private (string Path, MediaKind Kind, bool Still)? libraryMetadataPending;
    private readonly Grid libraryFooter = new() { Height = 42, ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
    private readonly Dictionary<string, LibraryCard> libraryCards = new(StringComparer.Ordinal);
    private bool libraryRefreshing;
    private int libraryTotal = -1;

    private Control BuildLibrary(bool compact)
    {
        EditorStrings.Bind(librarySearch, TextBox.PlaceholderTextProperty, "Search media");
        Avalonia.Automation.AutomationProperties.SetName(librarySearch, "Search media");
        librarySearch.TextChanged += (_, _) => RefreshLibrary(force: true);
        librarySort.SelectionChanged += (_, _) => RefreshLibrary(force: true);
        libraryList.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel());
        libraryList.ItemTemplate = new FuncDataTemplate<LibraryItem>((item, _) => item is null ? null : BuildLibraryItem(item));
        ScrollViewer.SetHorizontalScrollBarVisibility(libraryList, ScrollBarVisibility.Disabled);
        insertAsset.IsVisible = insertAsset.IsEnabled = false;
        insertAsset.Click += (_, _) => ShowInsertMenu();
        libraryList.SelectionChanged += (_, _) => UpdateLibrarySelection();
        libraryMessage.TextWrapping = TextWrapping.Wrap;
        libraryDetails.TextWrapping = TextWrapping.NoWrap;
        libraryDetails.TextTrimming = TextTrimming.CharacterEllipsis;
        libraryTechnical.TextTrimming = TextTrimming.CharacterEllipsis;
        insertAsset.Height = insertAsset.MinHeight = 34;
        insertAsset.FontSize = 12;
        Place(libraryFooter, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0,
            Children = { libraryDetails, libraryTechnical } }, 0);
        Place(libraryFooter, insertAsset, 1);
        libraryMessage.IsVisible = false;
        libraryEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        libraryEmpty.VerticalAlignment = VerticalAlignment.Center;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Place(header, EditorStrings.Title("Project media"), 0);
        Place(header, libraryImport, 1);
        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Place(filters, librarySearch, 0);
        Place(filters, librarySort, 1);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"), RowSpacing = 6 };
        content.Children.Add(header);
        Grid.SetRow(filters, 1); content.Children.Add(filters);
        Grid.SetRow(libraryList, 2); content.Children.Add(libraryList);
        Grid.SetRow(libraryEmpty, 2); content.Children.Add(libraryEmpty);
        Grid.SetRow(libraryFooter, 3); content.Children.Add(libraryFooter);
        Grid.SetRow(libraryMessage, 4); content.Children.Add(libraryMessage);
        LocalizeLibrary();
        var card = EditorTheme.Card(content, new Thickness(compact ? 8 : 10));
        DragDrop.SetAllowDrop(card, true);
        DragDrop.AddDragOverHandler(card, (_, e) =>
        {
            e.DragEffects = workspace is not null && !loading && e.DataTransfer.Contains(DataFormat.File)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(card, async (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToArray() ?? [];
            e.Handled = true;
            if (workspace is null || loading || files.Length == 0) return;
            var cancellation = workspaceLifetime.Token;
            loading = true;
            RefreshControls();
            string? failure = null;
            try
            {
                SetMessage("Importing media…");
                foreach (var file in files)
                {
                    cancellation.ThrowIfCancellationRequested();
                    try { await using var input = await file.OpenReadAsync(); await ImportAsync(input, file.Name, null, null); }
                    catch (Exception error) when (!cancellation.IsCancellationRequested)
                    { failure = $"Could not import {file.Name}. {error.Message}"; }
                }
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
            displayedAssets = items;
            var selectedFile = (libraryList.SelectedItem as LibraryItem)?.Asset.FileName;
            libraryCards.Clear();
            libraryList.ItemsSource = items;
            libraryList.SelectedItem = items.FirstOrDefault(item => item.Asset.FileName == selectedFile);
        }
        if (!changed) return;
        libraryEmpty.Text = EditorStrings.Get(all.Length == 0 ? "No media imported" : "No matching media");
        libraryEmpty.IsVisible = items.Length == 0;
        libraryFooter.IsVisible = all.Length > 0;
        insertAsset.IsVisible = all.Length > 0;
        UpdateLibrarySelection();
    }

    private static string LibraryKind(MediaAsset asset) => asset.IsStill
        ? Path.GetExtension(asset.Name).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "PNG" : "JPEG"
        : EditorStrings.Get(asset.Kind.ToString());

    private void UpdateLibrarySelection()
    {
        var item = libraryList.SelectedItem as LibraryItem;
        insertAsset.IsEnabled = item is not null;
        foreach (var (name, card) in libraryCards) card.SetSelected(name == item?.Asset.FileName);
        if (item is null)
        {
            CancelLibraryMetadata();
            libraryDetails.Text = libraryTechnical.Text = "";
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

    private Control BuildLibraryItem(LibraryItem item)
    {
        var card = new LibraryCard(item.Asset);
        if (item.Available && item.Asset is { Kind: MediaKind.Video, IsStill: false } &&
            backend is IMediaScrubBackend reader && workspace is { } source)
        {
            var path = source.AssetPath(item.Asset);
            card.ReadFrame = (time, token) => reader.ReadThumbnailAsync(path, time, token);
            card.WorkspaceToken = workspaceLifetime.Token;
        }
        libraryCards[item.Asset.FileName] = card;
        card.SetPreview(previews.GetValueOrDefault(item.Asset.FileName));
        card.SetSelected((libraryList.SelectedItem as LibraryItem)?.Asset.FileName == item.Asset.FileName);
        return card;
    }

    private sealed class LibraryCard : Border
    {
        private readonly Image image = new() { Stretch = Stretch.UniformToFill };
        private readonly LibraryWaveform waveform = new();
        private readonly Border marker = new() { Background = Brushes.White, Width = 2, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch, IsVisible = false, IsHitTestVisible = false };
        private readonly MediaAsset asset;
        private MediaPreview? preview;
        public Func<long, CancellationToken, Task<Bitmap?>>? ReadFrame { get; set; }
        public CancellationToken WorkspaceToken { get; set; }
        private CancellationTokenSource? scrub;
        private Bitmap? precise;
        private bool selected;
        private static readonly IBrush SelectedBorder = Brush.Parse("#8AB5E2");
        private static readonly IBrush CardBackground = Brush.Parse("#25282B");

        public LibraryCard(MediaAsset asset)
        {
            this.asset = asset;
            Width = 156;
            Padding = new Thickness(5);
            Background = CardBackground;
            BorderThickness = new Thickness(1);
            BorderBrush = Brushes.Transparent;
            CornerRadius = new CornerRadius(6);
            var thumb = new Grid { Background = EditorTheme.Canvas, Width = 144, Height = 81, ClipToBounds = true };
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
            var detail = EditorTheme.Label($"{LibraryKind(asset)} · {TimelineSurface.FormatTime(asset.DurationMs, false)}", 11);
            detail.Foreground = Brush.Parse("#C0CAD2");
            Child = new StackPanel { Width = 144, Spacing = 3, Children = { thumb, name, detail } };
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

        public void SetSelected(bool value)
        {
            if (selected == value) return;
            selected = value;
            BorderBrush = value ? SelectedBorder : Brushes.Transparent;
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

    private void ShowInsertMenu()
    {
        if (libraryList.SelectedItem is not LibraryItem selectedItem) return;
        var items = new List<MenuItem>();
        foreach (var track in document.Tracks.Where(track => track.Kind == selectedItem.Asset.Kind))
        {
            var menu = new MenuItem { Header = TrackLabel(track) };
            menu.Click += async (_, _) => await RunTimelineActionAsync(async () =>
                await PlaceAssetAsync(selectedItem.Asset, track.Id, position));
            items.Add(menu);
        }
        var create = EditorStrings.Menu(selectedItem.Asset.Kind == MediaKind.Audio ? "New audio track" : "New video track");
        create.Click += async (_, _) => await RunTimelineActionAsync(async () =>
        {
            var track = await AddTrackAsync(selectedItem.Asset.Kind);
            await PlaceAssetAsync(selectedItem.Asset, track.Id, position);
        });
        items.Add(create);
        new MenuFlyout { ItemsSource = items }.ShowAt(insertAsset);
    }

    private sealed record LibraryItem(MediaAsset Asset, bool Available)
    {
        public override string ToString() => Asset.Name;
    }

}
