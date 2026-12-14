using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

public sealed partial class EditorView
{
    // This reserved row keeps the strip outside the editor even at the top of a document.
    private readonly Border linkStrip = new() { IsVisible = false, Background = EditorTheme.Surface,
        BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(3, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch, Height = 30 };
    private readonly DispatcherTimer linkHideTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer linkShowTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Point linkHoverPoint;
    private bool linkPointerDown;
    private bool linkSelectionArmed;
    private int linkParagraph = -1;

    private Control BuildLinkedScriptBody()
    {
        var view = script.TextArea.TextView;
        AutomationProperties.SetName(linkStrip, EditorStrings.Get("Script links"));
        linkHideTimer.Tick += (_, _) => { linkHideTimer.Stop(); HideLinkStrip(); };
        linkShowTimer.Tick += (_, _) => { linkShowTimer.Stop(); if (!linkPointerDown) ShowLinksAt(linkHoverPoint); };
        linkStrip.PointerEntered += (_, _) => { linkHideTimer.Stop(); linkShowTimer.Stop(); };
        linkStrip.PointerExited += (_, _) => linkHideTimer.Start();
        view.PointerMoved += (_, e) =>
        {
            if (linkPointerDown) return;
            linkHoverPoint = e.GetPosition(view);
            linkHideTimer.Stop();
            linkShowTimer.Stop();
            linkShowTimer.Start();
        };
        view.PointerExited += (_, _) => { linkShowTimer.Stop(); if (linkStrip.IsVisible) linkHideTimer.Start(); };
        view.PointerPressed += (_, _) => { linkPointerDown = true; HideLinkStrip(); };
        view.PointerReleased += (_, e) =>
        {
            linkPointerDown = false;
            if (e.Pointer.Type == PointerType.Touch)
            {
                linkHoverPoint = e.GetPosition(view);
                linkShowTimer.Start();
            }
        };
        view.PointerCaptureLost += (_, _) => { linkPointerDown = false; HideLinkStrip(); };
        view.ScrollOffsetChanged += (_, _) => HideLinkStrip();
        return script;
    }

    private void HideLinkStrip()
    {
        linkShowTimer.Stop();
        linkHideTimer.Stop();
        linkStrip.IsVisible = false;
        linkParagraph = -1;
    }

    private void ShowLinksAt(Point point)
    {
        var view = script.TextArea.TextView;
        if (!view.VisualLinesValid || binding is null) return;
        var line = view.VisualLines.FirstOrDefault(item => point.Y + view.VerticalOffset >= item.VisualTop &&
            point.Y + view.VerticalOffset < item.VisualTop + item.Height)?.FirstDocumentLine;
        if (line is null) { HideLinkStrip(); return; }
        var first = line;
        var last = line;
        while (first.PreviousLine is { } previous && !string.IsNullOrWhiteSpace(script.Document.GetText(previous))) first = previous;
        while (last.NextLine is { } next && !string.IsNullOrWhiteSpace(script.Document.GetText(next))) last = next;
        var start = binding.ToDocumentIndex(first.Offset);
        var end = binding.ToDocumentIndex(last.EndOffset);
        var snapshot = connection?.Timeline?.Snapshot();
        var matches = clips.Where(link => link.Start is int at && at < end && at + link.Length > start)
            .Select(link => (Link: link, Clip: link.TimelineClipId is Guid id ? snapshot?.FindClip(id) : null))
            .OrderBy(item => item.Clip?.Asset.Kind == MediaKind.Video ? 0 : item.Clip?.Asset.Kind == MediaKind.Audio ? 1 : 2)
            .ThenBy(item => item.Clip is { } c ? snapshot?.Tracks.FirstOrDefault(t => t.Id == snapshot.TrackFor(c))?.Order ?? int.MaxValue : int.MaxValue)
            .ThenBy(item => item.Clip?.StartMs ?? long.MaxValue).ToArray();
        if (matches.Length == 0) { HideLinkStrip(); return; }
        linkHideTimer.Stop();
        if (linkParagraph == first.LineNumber && linkStrip.IsVisible) return;
        linkParagraph = first.LineNumber;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (link, clip) in matches)
        {
            var track = clip is null ? null : snapshot?.Tracks.FirstOrDefault(t => t.Id == snapshot.TrackFor(clip));
            var trackName = track is null ? "" : $"{(track.Kind == MediaKind.Video ? "V" : "A")}{track.Order + 1}  ";
            var name = clip?.Asset.Name ?? link.Name;
            var button = EditorTheme.Button("", quiet: true);
            button.Content = new TextBlock { Text = trackName + name, MaxWidth = 115, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            button.Height = 26; button.MinHeight = 0; button.MinWidth = 0; button.Padding = new Thickness(5, 0);
            button.IsEnabled = clip is not null;
            AutomationProperties.SetName(button, EditorStrings.Get("Linked to script") + " " + name);
            ToolTip.SetTip(button, clip is null ? name : $"{name} · {TimelineSurface.FormatTime(clip.StartMs)}");
            button.Click += (_, _) =>
            {
                if (link.TimelineClipId is not Guid id) return;
                if (compact) SelectWorkspace(WorkspaceSection.Video);
                timeline.JumpToLinkedClip(id);
            };
            var remove = EditorStrings.Button("Unlink", quiet: true);
            remove.Content = "×";
            remove.Height = 26; remove.Width = 22; remove.MinHeight = remove.MinWidth = 0; remove.Padding = new Thickness(0);
            ToolTip.SetTip(remove, EditorStrings.Get("Unlink clip"));
            AutomationProperties.SetName(remove, EditorStrings.Get("Unlink clip") + " " + name);
            remove.Click += (_, _) => { connection?.Project.Detach(link.Id); HideLinkStrip(); RefreshDocument(); };
            row.Children.Add(new Border { BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Height = 28, Child = new StackPanel
                { Orientation = Orientation.Horizontal, Children = { button, remove } } });
        }
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.PointerWheelChanged += (_, e) =>
        {
            if (scroll.Extent.Width <= scroll.Viewport.Width || e.Delta.Y == 0) return;
            scroll.Offset = new Vector(scroll.Offset.X - e.Delta.Y * 110, 0);
            e.Handled = true;
        };
        linkStrip.Child = scroll;
        linkStrip.IsVisible = true;
    }

    private void LinkSelectedTextToClip(Guid clipId)
    {
        if (!linkSelectionArmed || section != WorkspaceSection.Script || binding is null || connection?.Timeline is not { } source ||
            switching || script.SelectionLength == 0) return;
        linkSelectionArmed = false;
        var clip = source.Snapshot().FindClip(clipId);
        if (clip is null) return;
        var start = binding.ToDocumentIndex(script.SelectionStart);
        var end = binding.ToDocumentIndex(script.SelectionStart + script.SelectionLength);
        if (end <= start) return;
        if (clips.Any(link => link.TimelineClipId == clip.Id && link.Start == start && link.Length == end - start)) return;
        connection.Project.AttachClip(start, end - start, clip.Id, clip.Asset.Name);
        RefreshDocument();
    }
}
