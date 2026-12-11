using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AnimaStory;

// Dragging a label adjusts the number while a normal tap still edits the field.
internal static class NumericScrub
{
    public static void Attach(Control label, NumericUpDown number, decimal increment)
    {
        IPointer? pointer = null;
        Point origin = default;
        decimal initial = 0;
        bool dragging = false;
        label.Cursor = new Cursor(StandardCursorType.SizeWestEast);
        EditorStrings.Bind(label, ToolTip.TipProperty, "Drag horizontally to adjust");
        label.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed || number.Value is not decimal value) return;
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
            if (dragging) { e.Pointer.Capture(null); e.Handled = true; }
            pointer = null;
            dragging = false;
        };
        label.PointerCaptureLost += (_, e) => { if (e.Pointer == pointer) { pointer = null; dragging = false; } };
    }
}
