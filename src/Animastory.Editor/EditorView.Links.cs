using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly Canvas linkOverlay = new() { IsHitTestVisible = true };
    private readonly Border linkStrip = new() { IsVisible = false, Background = EditorTheme.Surface,
        BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer linkHideTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private int linkParagraph = -1;

    private Control BuildLinkedScriptBody()
    {
        var body = new Grid { ClipToBounds = true };
        body.Children.Add(script);
        linkOverlay.Children.Add(linkStrip);
        body.Children.Add(linkOverlay);
        // Empty canvas must not intercept text input; only the floating strip is hit-testable.
        linkOverlay.Background = null;
        linkHideTimer.Tick += (_, _) => { linkHideTimer.Stop(); HideLinkStrip(); };
        linkStrip.PointerEntered += (_, _) => linkHideTimer.Stop();
        linkStrip.PointerExited += (_, _) => linkHideTimer.Start();
        script.TextArea.TextView.PointerMoved += (_, e) => ShowLinksAt(e.GetPosition(script.TextArea.TextView));
        script.TextArea.TextView.PointerExited += (_, _) => { if (linkStrip.IsVisible) linkHideTimer.Start(); };
        script.TextArea.TextView.PointerPressed += (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Touch) ShowLinksAt(e.GetPosition(script.TextArea.TextView));
        };
        return body;
    }

    private void HideLinkStrip()
    {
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
        if (line is null) return;
        var first = line;
        var last = line;
        while (first.PreviousLine is { } previous && !string.IsNullOrWhiteSpace(script.Document.GetText(previous))) first = previous;
        while (last.NextLine is { } next && !string.IsNullOrWhiteSpace(script.Document.GetText(next))) last = next;
        var start = binding.ToDocumentIndex(first.Offset);
        var end = binding.ToDocumentIndex(last.EndOffset);
        var matches = clips.Where(link => link.Start is int at && at < end && at + link.Length > start).ToArray();
        if (matches.Length == 0) { if (linkStrip.IsVisible) linkHideTimer.Start(); return; }
        linkHideTimer.Stop();
        if (linkParagraph == first.LineNumber && linkStrip.IsVisible) return;
        linkParagraph = first.LineNumber;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var link in matches)
        {
            var clip = link.TimelineClipId is Guid id ? connection?.Timeline?.Snapshot().FindClip(id) : null;
            var button = EditorTheme.Button(clip is null ? link.Name : $"{clip.Asset.Name} · {TimelineSurface.FormatTime(clip.StartMs)}", quiet: true);
            button.IsEnabled = clip is not null;
            button.Click += (_, _) => { if (link.TimelineClipId is Guid id) timeline.JumpToLinkedClip(id); };
            var remove = EditorStrings.Button("Unlink", quiet: true);
            remove.Content = "×";
            ToolTip.SetTip(remove, EditorStrings.Get("Unlink clip"));
            Avalonia.Automation.AutomationProperties.SetName(remove, EditorStrings.Get("Unlink clip"));
            remove.Click += (_, _) => { connection?.Project.Detach(link.Id); HideLinkStrip(); RefreshDocument(); };
            row.Children.Add(button);
            row.Children.Add(remove);
        }
        linkStrip.Child = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            MaxWidth = Math.Max(100, linkOverlay.Bounds.Width - 12) };
        var firstVisual = view.VisualLines.FirstOrDefault(item => item.FirstDocumentLine.LineNumber <= first.LineNumber && item.LastDocumentLine.LineNumber >= first.LineNumber);
        var lineTop = firstVisual is null ? point.Y : firstVisual.VisualTop - view.VerticalOffset;
        var position = view.TranslatePoint(new Point(0, Math.Max(0, lineTop - 38)), linkOverlay) ?? new Point(0, 0);
        Canvas.SetLeft(linkStrip, Math.Max(0, position.X));
        Canvas.SetTop(linkStrip, Math.Max(0, position.Y));
        linkStrip.IsVisible = true;
    }

    private void LinkSelectedTextToClip(Guid clipId)
    {
        if (section != WorkspaceSection.Script || binding is null || connection?.Timeline is not { } source ||
            switching || script.SelectionLength == 0) return;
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
