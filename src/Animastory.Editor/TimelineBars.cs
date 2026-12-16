using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Animastory;

// Keep the full viewport for clips. Only the exposed scrollbar receives pointer input.
internal sealed class TimelineBars
{
    private const int ThicknessPx = 12;
    private const int Proximity = 26;
    private readonly ScrollViewer horizontal, vertical;
    private readonly ScrollBar x, y;
    private readonly Grid host;
    private readonly int inset;
    private bool updating;
    private Point? pointer;
    private ScrollBar? dragging;

    public TimelineBars(Grid host, ScrollViewer horizontal, ScrollViewer vertical, int inset)
    {
        this.host = host;
        this.horizontal = horizontal;
        this.vertical = vertical;
        this.inset = inset;
        x = new ScrollBar { Orientation = Orientation.Horizontal, Height = ThicknessPx, AllowAutoHide = false,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(inset, 0, ThicknessPx, 0) };
        y = new ScrollBar { Orientation = Orientation.Vertical, Width = ThicknessPx, AllowAutoHide = false,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, TimelineSurface.RulerHeight, 0, ThicknessPx) };
        foreach (var bar in new[] { x, y })
        {
            host.Children.Add(bar);
            bar.AddHandler(InputElement.PointerPressedEvent, (_, _) => dragging = bar, RoutingStrategies.Tunnel, true);
            bar.AddHandler(InputElement.PointerReleasedEvent, (_, e) => { dragging = null; Locate(e); }, RoutingStrategies.Tunnel, true);
            bar.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => { dragging = null; Reveal(); }, RoutingStrategies.Bubble, true);
        }
        x.ValueChanged += (_, _) => { if (!updating) horizontal.Offset = new Vector(x.Value, 0); };
        y.ValueChanged += (_, _) => { if (!updating) vertical.Offset = new Vector(0, y.Value); };
        horizontal.ScrollChanged += (_, _) => Sync();
        vertical.ScrollChanged += (_, _) => Sync();
        host.AddHandler(InputElement.PointerMovedEvent, (_, e) => Locate(e), RoutingStrategies.Tunnel, true);
        host.PointerExited += (_, _) => { pointer = null; Reveal(); };
        Sync();
    }

    private void Locate(PointerEventArgs e)
    {
        if (dragging is null && e.GetCurrentPoint(host).Properties.IsLeftButtonPressed) pointer = null;
        else pointer = e.GetPosition(host);
        Reveal();
    }

    private void Sync()
    {
        updating = true;
        try
        {
            x.Maximum = Math.Max(0, horizontal.Extent.Width - horizontal.Viewport.Width);
            y.Maximum = Math.Max(0, vertical.Extent.Height - vertical.Viewport.Height);
            x.LargeChange = x.ViewportSize = horizontal.Viewport.Width;
            y.LargeChange = y.ViewportSize = vertical.Viewport.Height;
            x.Value = horizontal.Offset.X;
            y.Value = vertical.Offset.Y;
        }
        finally { updating = false; }
        Reveal();
    }

    private void Reveal()
    {
        var w = host.Bounds.Width;
        var h = host.Bounds.Height;
        x.IsVisible = x.Maximum > 0;
        y.IsVisible = y.Maximum > 0;
        SetNear(x, dragging == x || pointer is { } p && p.X >= inset && p.X <= w && p.Y >= h - Proximity && p.Y <= h);
        SetNear(y, dragging == y || pointer is { } q && q.Y >= TimelineSurface.RulerHeight && q.Y <= h && q.X >= w - Proximity && q.X <= w);
    }

    private static void SetNear(ScrollBar bar, bool near)
    {
        bar.Classes.Set("near", near);
        bar.IsHitTestVisible = near;
    }

    public bool ScrollWheel(PointerWheelEventArgs e)
    {
        var p = e.GetPosition(host);
        if (y.IsVisible && y.Bounds.Contains(p)) y.Value -= e.Delta.Y * TimelineSurface.TrackHeight;
        else if (x.IsVisible && x.Bounds.Contains(p)) x.Value -= (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X) * 64;
        else return false;
        return true;
    }
}
