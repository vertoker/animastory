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
    internal event Action<bool>? HistoryRequested;
    private readonly List<(Button Button, bool Redo)> historyButtons = [];

    private Button HistoryTool(bool redo)
    {
        var button = redo ? Tool(EditorIcon.Redo, "Redo") : Tool(EditorIcon.Undo, "Undo");
        button.IsEnabled = false;
        historyButtons.Add((button, redo));
        button.Click += (_, _) =>
        {
            if (surface.IsEffectivelyVisible) surface.Focus();
            HistoryRequested?.Invoke(redo);
        };
        return button;
    }

    internal void UpdateHistory(bool canUndo, bool canRedo)
    {
        foreach (var (button, redo) in historyButtons) button.IsEnabled = redo ? canRedo : canUndo;
    }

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
        var undo = HistoryTool(false);
        var redo = HistoryTool(true);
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
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { add, tracksMenu, magnet, blade, undo, redo, head, tail, trash }
        };
        if (compact)
            foreach (var b in row.Children) b.MinHeight = b.MinWidth = 42;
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

    private void RefreshTools(bool inside, bool hasClip)
    {
        blade.IsEnabled = head.IsEnabled = tail.IsEnabled = inside;
        trash.IsEnabled = hasClip && !clipChangeInFlight;
    }
}
