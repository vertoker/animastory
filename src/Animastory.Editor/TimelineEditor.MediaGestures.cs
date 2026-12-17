using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly Border marquee = new()
    {
        Background = Brush.Parse("#364990CE"), BorderBrush = EditorTheme.Accent, BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false, IsVisible = false
    };
    private static readonly Cursor CopyMediaCursor = new(StandardCursorType.DragCopy);
    private static readonly Cursor NoMediaCursor = new(StandardCursorType.No);
    private IPointer? libraryPointer;
    private Point gestureStart;
    private bool rectangle, draggingMedia;
    private LibraryItem? pendingSingle;
    private LibraryItem[] initialSelection = [];
    private MediaAsset[] dragAssets = [];
    private int selectionAnchor = -1;

    private MediaAsset[] SelectedMedia()
    {
        var selectedItems = libraryList.SelectedItems!.Cast<LibraryItem>().ToHashSet();
        return displayedAssets.Where(selectedItems.Contains).Select(i => i.Asset).ToArray();
    }

    private void EnableLibraryGestures(Grid body, bool compact)
    {
        body.ClipToBounds = true;
        body.Children.Add(marquee);
        libraryList.ContextRequested += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(true)?.DataContext is LibraryItem row &&
                !libraryList.SelectedItems!.Contains(row)) libraryList.SelectedItem = row;
            if (libraryList.SelectedItem is null) return;
            e.Handled = true;
            ShowInsertMenu();
        };
        if (compact) return;
        libraryList.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (libraryPointer is not null || e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(body).Properties.IsLeftButtonPressed ||
                e.Source is not Visual v || v.FindAncestorOfType<ScrollBar>(true) is not null ||
                v.FindAncestorOfType<Button>(true) is not null) return;
            var hit = v.FindAncestorOfType<ListBoxItem>(true)?.DataContext as LibraryItem;
            gestureStart = e.GetPosition(body);
            var keep = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            rectangle = hit is null || gestureStart.X < 14;
            libraryList.Focus();
            var selection = libraryList.SelectedItems!;
            if (rectangle)
            {
                if (!keep) selection.Clear();
                initialSelection = selection.Cast<LibraryItem>().ToArray();
            }
            else if (hit is not null)
            {
                var index = Array.IndexOf(displayedAssets, hit);
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && selectionAnchor >= 0 && selectionAnchor < displayedAssets.Length)
                {
                    if (!keep) selection.Clear();
                    for (int i = Math.Min(index, selectionAnchor); i <= Math.Max(index, selectionAnchor); i++)
                        if (!selection.Contains(displayedAssets[i])) selection.Add(displayedAssets[i]);
                }
                else
                {
                    selectionAnchor = index;
                    if (keep && selection.Contains(hit)) selection.Remove(hit);
                    else if (selection.Contains(hit)) pendingSingle = hit;
                    else { if (!keep) selection.Clear(); selection.Add(hit); }
                }
                dragAssets = SelectedMedia();
            }
            libraryPointer = e.Pointer;
            e.Pointer.Capture(libraryList);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        libraryList.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (libraryPointer != e.Pointer) return;
            var p = e.GetPosition(body);
            if (!draggingMedia && ((Vector)(p - gestureStart)).Length < 4) return;
            draggingMedia = true;
            if (rectangle)
            {
                var box = new Rect(gestureStart, p).Normalize().Intersect(new Rect(body.Bounds.Size));
                marquee.Margin = new Thickness(box.X, box.Y, 0, 0);
                marquee.Width = box.Width;
                marquee.Height = box.Height;
                marquee.IsVisible = true;
                var selection = libraryList.SelectedItems!;
                foreach (var container in libraryList.GetVisualDescendants().OfType<ListBoxItem>())
                {
                    if (container.DataContext is not LibraryItem row || container.TranslatePoint(default, body) is not Point origin) continue;
                    bool include = initialSelection.Contains(row) || box.Intersects(new Rect(origin, container.Bounds.Size));
                    if (include && !selection.Contains(row)) selection.Add(row);
                    if (!include && selection.Contains(row)) selection.Remove(row);
                }
            }
            else if (TopLevel.GetTopLevel(surface) is not null)
            {
                var drop = surface.DropAt(e.GetPosition(surface));
                surface.ShowDrop(drop is { } d ? PlanDrop(document, dragAssets, d.Track, d.Start) : []);
                libraryList.Cursor = surface.DropPreview.Count > 0 ? CopyMediaCursor : NoMediaCursor;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        libraryList.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (libraryPointer != e.Pointer) return;
            if (!draggingMedia && pendingSingle is { } single)
            {
                libraryList.SelectedItems!.Clear();
                libraryList.SelectedItem = single;
            }
            var drop = draggingMedia && !rectangle && TopLevel.GetTopLevel(surface) is not null
                ? surface.DropAt(e.GetPosition(surface)) : null;
            var assets = dragAssets;
            CancelLibraryGesture();
            e.Handled = true;
            if (drop is { } d && PlanDrop(document, assets, d.Track, d.Start).Length > 0)
                _ = InsertMediaAsync(assets, d.Track, d.Start);
        }, RoutingStrategies.Tunnel);
        libraryList.PointerCaptureLost += (_, e) => { if (libraryPointer == e.Pointer) CancelLibraryGesture(); };
        libraryList.DetachedFromVisualTree += (_, _) => CancelLibraryGesture();
        libraryList.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || libraryPointer is null) return;
            CancelLibraryGesture();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private void CancelLibraryGesture()
    {
        var pointer = libraryPointer;
        libraryPointer = null;
        if (pointer?.Captured == libraryList) pointer.Capture(null);
        marquee.IsVisible = draggingMedia = rectangle = false;
        libraryList.Cursor = null;
        initialSelection = [];
        dragAssets = [];
        pendingSingle = null;
        surface.ShowDrop([]);
    }

    private static TimelineClip[] PlanDrop(TimelineDocument model, MediaAsset[] assets, TimelineTrack target, long start)
    {
        if (start < 0 || !model.Tracks.Contains(target) || !assets.Any(a => a.Kind == target.Kind)) return [];
        var result = new List<TimelineClip>();
        foreach (var group in assets.GroupBy(a => a.Kind))
        {
            var lane = group.Key == target.Kind ? target : model.Tracks.FirstOrDefault(t => t.Kind == group.Key && !t.Disabled);
            if (lane is null) return [];
            var cursor = start;
            foreach (var asset in group)
            {
                if (cursor > TimelineDocument.MaxTimeMs - asset.DurationMs) return [];
                result.Add(new TimelineClip(Guid.NewGuid(), asset, cursor, 0, asset.DurationMs, lane.Id));
                cursor += asset.DurationMs;
            }
        }
        return result.ToArray();
    }

    private Task InsertMediaAsync(MediaAsset[] assets, TimelineTrack? target, long start) => RunTimelineActionAsync(async () =>
    {
        if (workspace is not { } source || assets.Length == 0) return;
        var cancel = workspaceLifetime.Token;
        Pause();
        await FlushAppearancesAsync();
        cancel.ThrowIfCancellationRequested();
        var first = await source.EditAsync(model =>
        {
            var lane = target ?? model.AddTrack(assets[0].Kind);
            var plan = PlanDrop(model, assets, lane, start);
            if (plan.Length == 0) throw new InvalidOperationException(EditorStrings.Get("Choose a compatible track."));
            foreach (var clip in plan) model.Overwrite(clip);
            return plan[0];
        }, cancel, "Placed clip", assets[0].Name);
        cancel.ThrowIfCancellationRequested();
        ShowClip(first);
    });

    private void ShowInsertMenu()
    {
        var assets = SelectedMedia();
        if (assets.Length == 0) return;
        var choices = new List<MenuItem>();
        foreach (var track in document.Tracks.Where(t => assets.Any(a => a.Kind == t.Kind)))
        {
            var menu = new MenuItem { Header = TrackLabel(track) };
            menu.Click += async (_, _) => await InsertMediaAsync(assets, track, position);
            choices.Add(menu);
        }
        var create = EditorStrings.Menu(assets[0].Kind == MediaKind.Audio ? "New audio track" : "New video track");
        create.Click += async (_, _) => await InsertMediaAsync(assets, null, position);
        choices.Add(create);
        var addToTimeline = EditorStrings.Menu("Add to timeline");
        addToTimeline.ItemsSource = choices;
        new MenuFlyout { ItemsSource = new[] { addToTimeline }, Placement = PlacementMode.Pointer }.ShowAt(libraryList);
    }
}
