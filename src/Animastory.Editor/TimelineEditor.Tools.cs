using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly Button magnet = Tool(EditorIcon.Magnet, "Snap to clip edges");
    private readonly Button blade = Tool(EditorIcon.Split, "Split at playhead");
    private readonly Button head = Tool(EditorIcon.TrimLeft, "Trim start to playhead");
    private readonly Button tail = Tool(EditorIcon.TrimRight, "Trim end to playhead");
    private readonly Button trash = Tool(EditorIcon.Delete, "Remove clip");
    private readonly Button selectedClipActions = Tool(EditorIcon.More, "Clip actions");
    private readonly Button touchPaste = Tool(EditorIcon.Paste, "Paste");
    private StackPanel? touchClipTools;
    internal event Action<bool>? SnapChanged;
    private Action? cancelTiming;
    internal readonly Button ExpandLibrary = Tool(EditorIcon.Expand, "Expand panel");

    internal bool SnapEnabled
    {
        get => surface.Snapping;
        set
        {
            surface.Snapping = value;
            WorkspaceToolbar.SetActive(magnet, value);
        }
    }

    private static Button Tool(EditorIcon icon, string label)
    {
        var button = WorkspaceToolbar.DockButton(label, EditorIcons.Create(icon));
        button.MinHeight = button.MinWidth = 34;
        button.Padding = new Thickness(5);
        return button;
    }

    private Control BuildTools(bool compact)
    {
        SnapEnabled = true;
        magnet.Click += (_, _) => { SnapEnabled = !SnapEnabled; SnapChanged?.Invoke(SnapEnabled); };
        void Edit(AppCommand command)
        {
            surface.Focus();
            RunShortcut(command, false);
        }
        blade.Click += (_, _) => Edit(AppCommand.Split);
        head.Click += (_, _) => Edit(AppCommand.TrimStart);
        tail.Click += (_, _) => Edit(AppCommand.TrimEnd);
        trash.Click += (_, _) => Edit(AppCommand.RemoveClip);
        if (compact) return BuildTouchTools();

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { add, tracksMenu, magnet, blade, head, tail, trash }
        };
        var strip = new ScrollViewer
        {
            Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        strip.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            if (strip.Extent.Width <= strip.Viewport.Width || e.Delta.Y == 0) return;
            strip.Offset = new Vector(strip.Offset.X - e.Delta.Y * 52, 0);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        return strip;
    }

    private Control BuildTouchTools()
    {
        const int touchSize = 44;
        var zoomOut = Tool(EditorIcon.Minus, "Zoom out timeline");
        var zoomIn = Tool(EditorIcon.Add, "Zoom in timeline");
        zoomOut.Click += (_, _) => Zoom(0.5);
        zoomIn.Click += (_, _) => Zoom(2);
        selectedClipActions.Click += (_, _) =>
        {
            clipActions.Placement = PlacementMode.Top;
            clipActions.ShowAt(selectedClipActions);
        };
        touchPaste.Click += (_, _) => PasteSelectedClip();
        foreach (var button in new[] { add, tracksMenu, magnet, blade, selectedClipActions, touchPaste, zoomOut, zoomIn })
        {
            button.MinWidth = button.MinHeight = touchSize;
            button.Padding = new Thickness(3);
        }

        touchClipTools = new StackPanel
        {
            Orientation = Orientation.Horizontal, IsVisible = false,
            Children = { blade, selectedClipActions }
        };
        var tools = new Grid { ColumnDefinitions = new("Auto,Auto,Auto,Auto,*,Auto,Auto") };
        Place(tools, add, 0);
        Place(tools, tracksMenu, 1);
        Place(tools, magnet, 2);
        Place(tools, touchClipTools, 3);
        Place(tools, touchPaste, 3);
        Place(tools, zoomOut, 5);
        Place(tools, zoomIn, 6);
        tools.SizeChanged += (_, args) => blade.IsVisible = args.NewSize.Width >= 7 * touchSize;
        return tools;
    }

    private void RefreshTools(bool inside, bool hasClip)
    {
        blade.IsEnabled = head.IsEnabled = tail.IsEnabled = inside;
        trash.IsEnabled = hasClip && !clipChangeInFlight;
        if (touchClipTools is not null)
        {
            touchClipTools.IsVisible = hasClip;
            touchPaste.IsVisible = !hasClip && CanPasteClip();
        }
    }
}
