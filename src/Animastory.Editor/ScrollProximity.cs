using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Animastory;

internal static class ScrollProximity
{
    private static bool installed;

    public static void Install()
    {
        if (installed) return;
        installed = true;
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<ScrollViewer>((viewer, args) =>
        {
            var horizontal = args.NameScope.Find<ScrollBar>("PART_HorizontalScrollBar");
            var vertical = args.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
            if (horizontal is null && vertical is null) return;
            void Update(ScrollBar? bar, PointerEventArgs? e)
            {
                if (bar is null) return;
                var p = e?.GetPosition(bar);
                var near = bar.IsVisible && p is Point pos && new Rect(bar.Bounds.Size).Inflate(14).Contains(pos);
                bar.Classes.Set("near", near);
            }
            void Move(object? sender, PointerEventArgs e)
            {
                if (e.Pointer.Type == PointerType.Touch) return;
                Update(horizontal, e);
                Update(vertical, e);
            }
            void Leave(object? sender, PointerEventArgs e)
            {
                Update(horizontal, null);
                Update(vertical, null);
            }
            void Wheel(object? sender, PointerWheelEventArgs e)
            {
                if (horizontal is not { IsVisible: true } || e.Delta.Y == 0 ||
                    !new Rect(horizontal.Bounds.Size).Contains(e.GetPosition(horizontal))) return;
                viewer.Offset = new Vector(viewer.Offset.X - e.Delta.Y * 52, viewer.Offset.Y);
                e.Handled = true;
            }
            void Clear(object? sender, TemplateAppliedEventArgs e)
            {
                if (ReferenceEquals(args, e)) return;
                viewer.RemoveHandler(InputElement.PointerMovedEvent, Move);
                viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, Wheel);
                viewer.PointerExited -= Leave;
                viewer.TemplateApplied -= Clear;
            }
            viewer.AddHandler(InputElement.PointerMovedEvent, Move, RoutingStrategies.Tunnel, true);
            viewer.AddHandler(InputElement.PointerWheelChangedEvent, Wheel, RoutingStrategies.Tunnel);
            viewer.PointerExited += Leave;
            // Reapplying a template replaces both bar instances.
            viewer.TemplateApplied += Clear;
        });
    }
}
