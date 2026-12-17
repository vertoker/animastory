using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using System.ComponentModel;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly Button magnet = Tool(EditorIcon.Magnet, "Snap to clip edges");
    private readonly Button blade = Tool(EditorIcon.Split, "Split at playhead");
    private readonly Button head = Tool(EditorIcon.TrimLeft, "Trim start to playhead");
    private readonly Button tail = Tool(EditorIcon.TrimRight, "Trim end to playhead");
    private readonly Button trash = Tool(EditorIcon.Delete, "Remove clip");
    private readonly Button fitTimeline = Tool(EditorIcon.FitTimeline, "Fit timeline");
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
        fitTimeline.Click += (_, _) => FitWholeTimeline();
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
            Children = { add, tracksMenu, magnet, blade, head, tail, trash, fitTimeline }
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
        selectedClipActions.Click += (_, _) => ShowClipActions(PlacementMode.Top);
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

    private void ShowClipActions(PlacementMode desktopPlacement)
    {
        if (touchClipTools is not null && TopLevel.GetTopLevel(surface) is { } root)
        {
            // A long press can make the clip tools visible just before opening the menu.
            root.UpdateLayout();
            if (selectedClipActions.TranslatePoint(default, root) is { } toolbar &&
                Preview.TranslatePoint(new Point(0, Preview.Bounds.Height), root) is { } transport)
            {
                var protectedBottom = transport.Y;
                if (Inspector.IsEffectivelyVisible && Inspector.TranslatePoint(default, root) is { } inspectorBody)
                    protectedBottom = Math.Max(protectedBottom, inspectorBody.Y);
                clipActions.Placement = PlacementMode.Top;
                clipActions.HeightLimit = Math.Max(56, toolbar.Y - protectedBottom - 8);
                clipActions.ShowAt(selectedClipActions);
                return;
            }
        }

        clipActions.Placement = desktopPlacement;
        clipActions.HeightLimit = double.PositiveInfinity;
        clipActions.ShowAt(surface);
    }

    private sealed class ClipActionsFlyout : MenuFlyout
    {
        public double HeightLimit { get; set; } = double.PositiveInfinity;
        private IPointer? touch;
        private ScrollViewer? touchScroll;
        private double touchY;
        private double scrollStart;
        private bool dragged;

        protected override Control CreatePresenter()
        {
            var presenter = base.CreatePresenter();
            presenter.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
            {
                if (!double.IsFinite(HeightLimit) || args.Pointer.Type != PointerType.Touch) return;
                touch = args.Pointer;
                touchScroll = presenter.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                touchY = args.GetPosition(presenter).Y;
                scrollStart = touchScroll?.Offset.Y ?? 0;
                dragged = false;
            }, RoutingStrategies.Tunnel);
            presenter.AddHandler(InputElement.PointerMovedEvent, (_, args) =>
            {
                if (args.Pointer != touch) return;
                var delta = touchY - args.GetPosition(presenter).Y;
                if (!dragged)
                {
                    if (Math.Abs(delta) < 8) return;
                    dragged = true;
                    args.Pointer.Capture(presenter);
                }
                if (touchScroll is not null) touchScroll.Offset = new Vector(0, scrollStart + delta);
                args.Handled = true;
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            presenter.AddHandler(InputElement.PointerReleasedEvent, (_, args) =>
            {
                if (args.Pointer != touch) return;
                if (dragged)
                {
                    args.Handled = true;
                    if (args.Pointer.Captured == presenter) args.Pointer.Capture(null);
                }
                touch = null;
                touchScroll = null;
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            return presenter;
        }

        protected override void OnOpening(CancelEventArgs args)
        {
            touch = null;
            touchScroll = null;
            if (Popup.Child is { } presenter) presenter.MaxHeight = HeightLimit;
            base.OnOpening(args);
        }
    }

    private void RefreshTools(bool inside, bool hasClip)
    {
        fitTimeline.IsEnabled = document.DurationMs > 0;
        blade.IsEnabled = head.IsEnabled = tail.IsEnabled = inside;
        trash.IsEnabled = hasClip && !clipChangeInFlight;
        if (touchClipTools is not null)
        {
            touchClipTools.IsVisible = hasClip;
            touchPaste.IsVisible = !hasClip && CanPasteClip();
        }
    }
}
