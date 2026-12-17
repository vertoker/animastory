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
    private readonly Border linkStrip = new() { IsVisible = false, Background = EditorTheme.Surface,
        BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(3, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch, Height = 30 };

    private bool linkPointerDown;
    private ScriptLinkReturn? scriptLinkReturn;
    private sealed record ScriptLinkReturn(bool Expanded, double HorizontalOffset, double VerticalOffset);

    private Control BuildLinkedScriptBody()
    {
        AutomationProperties.SetName(linkStrip, EditorStrings.Get("Script links"));
        if (compact) linkStrip.Height = 48;
        script.TextArea.TextView.PointerPressed += (_, _) => linkPointerDown = true;
        script.TextArea.TextView.PointerReleased += (_, _) => linkPointerDown = false;
        script.TextArea.TextView.PointerCaptureLost += (_, _) => linkPointerDown = false;
        EditorStrings.Bind(script.TextArea, AutomationProperties.NameProperty, "Script");
        var placeholder = EditorStrings.Label("Start writing…", script.FontSize);
        placeholder.Margin = script.Padding;
        placeholder.VerticalAlignment = VerticalAlignment.Top;
        placeholder.IsHitTestVisible = false;
        placeholder.IsVisible = false;
        script.TextChanged += (_, _) => UpdatePlaceholder();
        script.PropertyChanged += (_, args) =>
        {
            if (args.Property == AvaloniaEdit.TextEditor.FontSizeProperty) placeholder.FontSize = script.FontSize;
            if (args.Property == AvaloniaEdit.TextEditor.IsReadOnlyProperty) UpdatePlaceholder();
        };
        return new Grid { Children = { script, placeholder } };

        void UpdatePlaceholder() => placeholder.IsVisible = !script.IsReadOnly && script.Document.TextLength == 0;
    }

    private void HideLinkStrip() => linkStrip.IsVisible = false;

    private void ShowCaretLinks()
    {
        if (binding is null) { HideLinkStrip(); return; }
        var position = binding.ToDocumentIndex(ToPlainOffset(script.Text ?? "", script.CaretOffset));
        var atEndOfLine = script.CaretOffset == script.Document.GetLineByOffset(script.CaretOffset).EndOffset;
        var snapshot = connection?.Timeline?.Snapshot();
        var matches = clips.Where(link => link.Start is int at && at <= position &&
            (position < at + link.Length || atEndOfLine && position == at + link.Length))
            .Select(link => (Link: link, Clip: link.TimelineClipId is Guid id ? snapshot?.FindClip(id) : null))
            .OrderBy(item => item.Clip?.Asset.Kind == MediaKind.Video ? 0 : item.Clip?.Asset.Kind == MediaKind.Audio ? 1 : 2)
            .ThenBy(item => item.Clip is { } c ? snapshot?.Tracks.FirstOrDefault(t => t.Id == snapshot.TrackFor(c))?.Order ?? int.MaxValue : int.MaxValue)
            .ThenBy(item => item.Clip?.StartMs ?? long.MaxValue).ToArray();
        if (matches.Length == 0) { HideLinkStrip(); return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var buttonHeight = compact ? 44 : 26;
        foreach (var (link, clip) in matches)
        {
            var track = clip is null ? null : snapshot?.Tracks.FirstOrDefault(t => t.Id == snapshot.TrackFor(clip));
            var trackName = track is null ? "" : $"{(track.Kind == MediaKind.Video ? "V" : "A")}{track.Order + 1}  ";
            var name = clip?.Asset.Name ?? link.Name;
            var button = EditorTheme.Button("", quiet: true);
            button.Content = new TextBlock { Text = trackName + name, MaxWidth = compact ? 164 : 145, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            button.Height = buttonHeight; button.MinHeight = 0; button.MinWidth = 0; button.Padding = new Thickness(5, 0);
            button.IsEnabled = clip is not null;
            AutomationProperties.SetName(button, EditorStrings.Get("Linked to script") + " " + name);
            ToolTip.SetTip(button, clip is null ? name : $"{name} · {TimelineSurface.FormatTime(clip.StartMs)}");
            button.Click += (_, _) =>
            {
                if (link.TimelineClipId is not Guid id) return;
                timeline.JumpToLinkedClip(id, ShowLinkedClipTimeline);
            };
            var remove = EditorStrings.Button("Unlink", quiet: true);
            remove.Content = "×";
            remove.Height = buttonHeight; remove.Width = compact ? 44 : 22; remove.MinHeight = remove.MinWidth = 0; remove.Padding = new Thickness(0);
            ToolTip.SetTip(remove, EditorStrings.Get("Unlink clip"));
            AutomationProperties.SetName(remove, EditorStrings.Get("Unlink clip") + " " + name);
            remove.Click += (_, _) => { connection?.Project.Detach(link.Id); HideLinkStrip(); RefreshDocument(); };
            row.Children.Add(new Border { BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Height = buttonHeight + 2, Child = new StackPanel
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

    private void ShowLinkedClipTimeline()
    {
        if (!compact && !panelExpanded) return;
        var returnTo = new ScriptLinkReturn(panelExpanded, script.HorizontalOffset, script.VerticalOffset);
        if (compact) SelectWorkspace(WorkspaceSection.Video);
        else SetPanelExpanded(false, focusScript: false);
        scriptLinkReturn = returnTo;
        Dispatcher.UIThread.Post(() =>
        {
            if (scriptLinkReturn == returnTo) timeline.FocusLinkedClip();
        }, DispatcherPriority.Loaded);
    }

    private bool ReturnFromLinkedClip()
    {
        if (scriptLinkReturn is not { } returnTo) return false;
        scriptLinkReturn = null;
        if (section != WorkspaceSection.Script) SelectWorkspace(WorkspaceSection.Script);
        SetPanelExpanded(returnTo.Expanded, focusScript: !compact);
        var source = connection;
        Dispatcher.UIThread.Post(() =>
        {
            if (connection != source || section != WorkspaceSection.Script) return;
            script.ScrollToHorizontalOffset(returnTo.HorizontalOffset);
            script.ScrollToVerticalOffset(returnTo.VerticalOffset);
        }, DispatcherPriority.Loaded);
        return true;
    }
}
