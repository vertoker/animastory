using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;

namespace Animastory;

// Dragging a label adjusts the number while a normal tap still edits the field.
internal static class NumericScrub
{
    public static Control Label(TextBlock caption, NumericUpDown number, decimal increment, Action? commit = null,
        Action? started = null, Action<bool>? completed = null, Action<Action>? registerCancel = null)
    {
        var marker = EditorTheme.Label("↔", 10);
        marker.IsHitTestVisible = false;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 3,
            Children = { caption, marker } };
        Grid.SetColumn(marker, 1);
        var handle = new Border
        {
            Background = Brushes.Transparent, MinHeight = 32, Child = grid,
            VerticalAlignment = VerticalAlignment.Center
        };
        Attach(handle, number, increment, commit, started, completed, registerCancel);
        return handle;
    }

    private static void Attach(Control label, NumericUpDown number, decimal increment, Action? commit,
        Action? started, Action<bool>? completed, Action<Action>? registerCancel)
    {
        IPointer? pointer = null;
        Point origin = default;
        decimal initial = 0;
        bool dragging = false;
        TopLevel? top = null;
        void StopKeys()
        {
            if (top is null) return;
            top.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            top = null;
        }
        void Cancel()
        {
            if (pointer is null) return;
            var active = dragging;
            var current = pointer;
            pointer = null;
            dragging = false;
            StopKeys();
            if (active)
            {
                number.Value = initial;
                completed?.Invoke(false);
                if (current.Captured == label) current.Capture(null);
            }
        }
        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || !dragging) return;
            Cancel();
            e.Handled = true;
        }
        registerCancel?.Invoke(Cancel);
        label.Cursor = new Cursor(StandardCursorType.SizeWestEast);
        EditorStrings.Bind(label, ToolTip.TipProperty, "Drag horizontally to adjust");
        label.PointerPressed += (_, e) =>
        {
            if (pointer is not null || !e.GetCurrentPoint(label).Properties.IsLeftButtonPressed || number.Value is not decimal value) return;
            pointer = e.Pointer;
            origin = e.GetPosition(label);
            initial = value;
            dragging = false;
        };
        label.PointerMoved += (_, e) =>
        {
            if (e.Pointer != pointer) return;
            var point = e.GetPosition(label);
            var delta = point.X - origin.X;
            if (!dragging && Math.Abs(delta) >= 5 && Math.Abs(delta) > Math.Abs(point.Y - origin.Y))
            {
                dragging = true;
                top = TopLevel.GetTopLevel(label);
                top?.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
                started?.Invoke();
                e.Pointer.Capture(label);
            }
            if (!dragging) return;
            var steps = (decimal)Math.Round(delta / 4, MidpointRounding.AwayFromZero);
            number.Value = Math.Clamp(initial + steps * increment, number.Minimum, number.Maximum);
            e.Handled = true;
        };
        label.PointerReleased += (_, e) =>
        {
            if (e.Pointer != pointer) return;
            var wasDragging = dragging;
            pointer = null;
            dragging = false;
            StopKeys();
            if (!wasDragging) return;
            e.Pointer.Capture(null);
            e.Handled = true;
            if (number.Value != initial) commit?.Invoke();
            completed?.Invoke(true);
        };
        label.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer != pointer) return;
            Cancel();
        };
    }
}
