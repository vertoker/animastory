using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Media;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly TextBox librarySearch = new();
    private readonly ComboBox librarySort = new() { MinWidth = 115, SelectedIndex = 0 };
    private readonly TextBlock libraryDetails = EditorTheme.Label("");
    private bool libraryRefreshing;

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
        libraryMessage.TextWrapping = libraryDetails.TextWrapping = TextWrapping.Wrap;
        libraryMessage.IsVisible = false;
        libraryEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        libraryEmpty.VerticalAlignment = VerticalAlignment.Center;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Place(header, EditorStrings.Title("Project media"), 0);
        Place(header, libraryImport, 1);
        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Place(filters, librarySearch, 0);
        Place(filters, librarySort, 1);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"), RowSpacing = 6 };
        content.Children.Add(header);
        Grid.SetRow(filters, 1); content.Children.Add(filters);
        Grid.SetRow(libraryList, 2); content.Children.Add(libraryList);
        Grid.SetRow(libraryEmpty, 2); content.Children.Add(libraryEmpty);
        Grid.SetRow(libraryDetails, 3); content.Children.Add(libraryDetails);
        Grid.SetRow(insertAsset, 4); content.Children.Add(insertAsset);
        Grid.SetRow(libraryMessage, 5); content.Children.Add(libraryMessage);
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
        var all = workspace is { } source ? source.Assets().Select(asset => new LibraryItem(asset, source.HasAsset(asset),
            previews.GetValueOrDefault(asset.FileName)?.Frames.FirstOrDefault())).ToArray() : [];
        var filtered = all.Where(item => item.Asset.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        var items = (librarySort.SelectedIndex switch
        {
            1 => filtered.OrderBy(item => item.Asset.DurationMs).ThenBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => filtered.OrderBy(item => item.Asset.Kind).ThenBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => filtered.OrderBy(item => item.Asset.Name, StringComparer.CurrentCultureIgnoreCase)
        }).ToArray();
        if (!force && displayedAssets.SequenceEqual(items)) return;
        displayedAssets = items;
        var selectedFile = (libraryList.SelectedItem as LibraryItem)?.Asset.FileName;
        libraryList.ItemsSource = items;
        libraryList.SelectedItem = items.FirstOrDefault(item => item.Asset.FileName == selectedFile);
        libraryEmpty.Text = EditorStrings.Get(all.Length == 0 ? "No media imported" : "No matching media");
        libraryEmpty.IsVisible = items.Length == 0;
        insertAsset.IsVisible = all.Length > 0;
        UpdateLibrarySelection();
    }

    private void UpdateLibrarySelection()
    {
        var item = libraryList.SelectedItem as LibraryItem;
        insertAsset.IsEnabled = item is not null;
        libraryDetails.Text = item is null ? EditorStrings.Get("Select media to see details") :
            $"{item.Asset.Name}\n{EditorStrings.Get(item.Asset.Kind.ToString())} · {TimelineSurface.FormatTime(item.Asset.DurationMs, false)} · " +
            EditorStrings.Get(item.Available ? "Available" : "Waiting for file") +
            (item.Asset.HasAudio ? " · " + EditorStrings.Get("Audio included") : "");
    }

    private Control BuildLibraryItem(LibraryItem item)
    {
        var asset = item.Asset;
        var name = EditorTheme.Title(asset.Name, 12);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var kind = EditorStrings.Get(asset.Kind.ToString());
        var duration = EditorTheme.Label($"{kind} · {TimelineSurface.FormatTime(asset.DurationMs, false)}", 11);
        var image = new Image { Source = item.Thumbnail, Stretch = Stretch.UniformToFill };
        var thumb = new Border { Background = EditorTheme.Surface, Width = 146, Height = 82, CornerRadius = new CornerRadius(5),
            ClipToBounds = true, Child = item.Thumbnail is not null ? image :
                new TextBlock { Text = kind, FontSize = 11, Foreground = EditorTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };
        thumb.PointerMoved += (_, args) =>
        {
            if (!previews.TryGetValue(asset.FileName, out var preview) || preview.Frames.Count == 0 || thumb.Bounds.Width <= 0) return;
            var fraction = Math.Clamp(args.GetPosition(thumb).X / thumb.Bounds.Width, 0, 0.999999);
            image.Source = preview.Frames[(int)(fraction * preview.Frames.Count)];
        };
        thumb.PointerExited += (_, _) => image.Source = item.Thumbnail;
        var card = new StackPanel { Width = 146, Spacing = 3, Children = { thumb, name, duration } };
        ToolTip.SetTip(card, asset.Name);
        return card;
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

    private sealed record LibraryItem(MediaAsset Asset, bool Available, Avalonia.Media.Imaging.Bitmap? Thumbnail)
    {
        public override string ToString() => Asset.Name;
    }

}
