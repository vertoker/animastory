using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal enum GizmoMode { Move, Rotate, Scale }
    private TransformHandles handles = null!;
    private readonly Dictionary<GizmoMode, Button> modes = [];
    internal bool GizmosVisible => handles.IsVisible;

    internal void ShowGizmos(bool show)
    {
        if (!show) handles.Cancel();
        handles.IsVisible = show && backend.SupportsVideoComposition;
        handles.InvalidateVisual();
    }

    private void BuildGizmos(bool compact)
    {
        handles = new TransformHandles(this, compact) { ZIndex = int.MaxValue, IsVisible = false, Focusable = true };
        Avalonia.Automation.AutomationProperties.SetName(handles, "Preview transform");
        picture.Children.Add(handles);
        var tools = new Grid { ColumnDefinitions = new(compact ? "*,*,*,48,48" : "*,*,*"), ColumnSpacing = 3 };
        if (compact)
        {
            // The timeline toolbar is covered by the inspector in portrait mode.
            foreach (var redo in new[] { false, true })
            {
                var button = HistoryTool(redo);
                button.MinHeight = 46;
                Grid.SetColumn(button, redo ? 4 : 3);
                tools.Children.Add(button);
            }
        }
        foreach (var (mode, icon, name) in new[]
        {
            (GizmoMode.Move, EditorIcon.Move, "Move (W)"), (GizmoMode.Rotate, EditorIcon.Rotate, "Rotate (E)"),
            (GizmoMode.Scale, EditorIcon.Scale, "Scale (R)")
        })
        {
            var button = Tool(icon, name);
            if (compact) button.MinHeight = 46;
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Click += (_, _) => SetGizmo(mode);
            modes.Add(mode, button);
            Grid.SetColumn(button, (int)mode);
            tools.Children.Add(button);
        }
        inspectorAppearance.Children.Insert(1, tools);
        SetGizmo(GizmoMode.Move);
    }

    internal void SetGizmo(GizmoMode mode)
    {
        handles.Cancel();
        handles.Mode = mode;
        foreach (var (key, button) in modes) WorkspaceToolbar.SetActive(button, key == mode);
        handles.InvalidateVisual();
    }

    private sealed class TransformHandles(TimelineEditor owner, bool compact) : Control
    {
        private static readonly Pen Outline = new(EditorTheme.Accent, 1.5);
        private readonly Pen horizontal = new(Brush.Parse("#ff8278"), compact ? 4 : 2.5);
        private readonly Pen vertical = new(Brush.Parse("#70dfa7"), compact ? 4 : 2.5);
        private static readonly Pen Halo = new(Brush.Parse("#BF0D1722"), 7);
        private static readonly Pen Rim = new(Brush.Parse("#E0101D2D"), 2);
        private static readonly Pen Ring = new(EditorTheme.Accent, 4);
        private IPointer? pointer;
        private Point origin, pivot;
        private ClipAppearance initial;
        private Guid active;
        private int axis;
        public GizmoMode Mode;
        private bool dragged;
        private double Radius => compact ? Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * .31, 42, 78)
            : Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * .20, 20, 58);
        private double HitRadius => compact ? 23 : 9;
        private double CenterRadius => compact ? 24 : 10;

        // Keep the full touch target inside the preview when a layer reaches an edge.
        private int DirectionX(Point center) => compact && center.X + Radius + HitRadius > Bounds.Width ? -1 : 1;
        private int DirectionY(Point center) => compact && center.Y < Radius + HitRadius ? 1 : -1;

        private IEnumerable<(TimelineTrack Track, TimelineClip Clip, Rect Box)> VisibleLayers()
        {
            for (var i = owner.document.Tracks.Count - 1; i >= 0; i--)
            {
                var t = owner.document.Tracks[i];
                if (t.Kind != MediaKind.Video || t.Disabled || !owner.lanes.TryGetValue(t.Id, out var lane) ||
                    lane.Clip is not { } clip || lane.Unavailable is not null) continue;
                var size = clip.Asset.IsStill ? lane.Still?.Source?.Size ?? default :
                    (lane.Transport.Surface as VlcVideoSurface)?.FrameSize ?? default;
                if (size.Width <= 0 || size.Height <= 0) size = Bounds.Size;
                if (size.Width <= 0 || size.Height <= 0) continue;
                var a = owner.AppearanceFor(clip);
                var factor = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height) * a.Scale;
                var center = new Point((.5 + a.X) * Bounds.Width, (.5 + a.Y) * Bounds.Height);
                yield return (t, clip, new Rect(center.X - size.Width * factor / 2, center.Y - size.Height * factor / 2,
                    size.Width * factor, size.Height * factor));
            }
        }

        private static Point Rotate(Point p, Point center, double degrees)
        {
            var angle = degrees * Math.PI / 180;
            var v = p - center;
            return center + new Vector(v.X * Math.Cos(angle) - v.Y * Math.Sin(angle), v.X * Math.Sin(angle) + v.Y * Math.Cos(angle));
        }

        public override void Render(DrawingContext dc)
        {
            dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            if (owner.selected is not Guid id) return;
            foreach (var (_, clip, box) in VisibleLayers())
            {
                if (clip.Id != id) continue;
                var center = box.Center;
                Point Corner(Point p) => Rotate(p, center, owner.AppearanceFor(clip).Rotation);
                var pts = new[] { Corner(box.TopLeft), Corner(box.TopRight), Corner(box.BottomRight), Corner(box.BottomLeft) };
                void Square(Point p, IBrush color)
                {
                    var half = compact ? 9 : 4;
                    dc.DrawRectangle(color, compact ? Rim : Outline, new Rect(p - new Vector(half, half), new Size(2 * half, 2 * half)), 2, 2);
                }
                for (int i = 0; i < 4; i++)
                {
                    dc.DrawLine(Outline, pts[i], pts[(i + 1) % 4]);
                    if (Mode == GizmoMode.Scale) Square(pts[i], Brushes.White);
                }
                var r = Radius;
                var dx = DirectionX(center);
                var dy = DirectionY(center);
                var x = center + new Vector(dx * r, 0);
                var y = center + new Vector(0, dy * r);
                if (Mode == GizmoMode.Rotate)
                {
                    if (compact) dc.DrawEllipse(null, Halo, center, r, r);
                    dc.DrawEllipse(null, compact ? Ring : Outline, center, r, r);
                    if (compact) dc.DrawEllipse(Brushes.White, Rim, x, 10, 10);
                }
                else
                {
                    void Axes(Pen h, Pen v)
                    {
                        dc.DrawLine(h, center, x);
                        dc.DrawLine(v, center, y);
                        if (Mode != GizmoMode.Move) return;
                        var length = compact ? 14 : 7;
                        var width = compact ? 10 : 5;
                        foreach (var sign in new[] { -1, 1 })
                        {
                            dc.DrawLine(h, x, x + new Vector(-dx * length, width * sign));
                            dc.DrawLine(v, y, y + new Vector(width * sign, -dy * length));
                        }
                    }
                    if (compact) Axes(Halo, Halo);
                    Axes(horizontal, vertical);
                    if (Mode == GizmoMode.Scale && compact)
                    {
                        Square(x, horizontal.Brush!);
                        Square(y, vertical.Brush!);
                    }
                    else if (Mode == GizmoMode.Scale)
                    {
                        dc.DrawEllipse(Brushes.White, Outline, x, 4, 4);
                        dc.DrawEllipse(Brushes.White, Outline, y, 4, 4);
                    }
                }
                if (compact)
                {
                    dc.DrawEllipse(Brushes.White, Rim, center, 12, 12);
                    dc.DrawEllipse(EditorTheme.AccentSurface, null, center, 6, 6);
                }
                else dc.DrawEllipse(Brushes.Black, Outline, center, 5, 5);
                break;
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            Focus();
            origin = e.GetPosition(this);
            var layers = VisibleLayers().ToArray();
            // The selected layer's handles remain grabbable over another layer.
            var target = layers.FirstOrDefault(l => l.Clip.Id == owner.selected &&
                IsHandle(origin, l.Box, owner.AppearanceFor(l.Clip).Rotation));
            if (target.Clip is null)
                target = layers.FirstOrDefault(l =>
                {
                    var a = owner.AppearanceFor(l.Clip);
                    return a.Opacity > 0 && l.Box.Contains(Rotate(origin, l.Box.Center, -a.Rotation));
                });
            if (target.Clip is null) return;
            owner.Pause();
            owner.SelectTrack(target.Track, target.Clip.Id);
            active = target.Clip.Id;
            initial = owner.AppearanceFor(target.Clip);
            pivot = target.Box.Center;
            var v = (Vector)(origin - pivot);
            dragged = false;
            axis = Mode != GizmoMode.Move || v.Length < CenterRadius ? 0 :
                Along(DirectionX(pivot) * v.X, v.Y) ? 1 : Along(DirectionY(pivot) * v.Y, v.X) ? 2 : 0;
            pointer = e.Pointer;
            pointer.Capture(this);
            owner.BeginAppearanceGesture();
            e.Handled = true;
        }

        private bool Along(double x, double y) => x >= 0 && x < Radius + HitRadius && Math.Abs(y) < HitRadius;
        private bool IsHandle(Point p, Rect box, double degrees)
        {
            var v = (Vector)(p - box.Center);
            if (v.Length < CenterRadius) return true;
            if (Mode == GizmoMode.Rotate) return Math.Abs(v.Length - Radius) < HitRadius;
            if (Along(DirectionX(box.Center) * v.X, v.Y) || Along(DirectionY(box.Center) * v.Y, v.X)) return true;
            if (Mode != GizmoMode.Scale) return false;
            var local = Rotate(p, box.Center, -degrees) - box.Center;
            return Math.Abs(Math.Abs(local.X) - box.Width / 2) <= HitRadius &&
                Math.Abs(Math.Abs(local.Y) - box.Height / 2) <= HitRadius;
        }

        protected override void OnPointerMoved(PointerEventArgs e) => ApplyDrag(e);

        private void ApplyDrag(PointerEventArgs e)
        {
            if (e.Pointer != pointer || owner.selected != active || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var p = e.GetPosition(this);
            var delta = p - origin;
            var from = (Vector)(origin - pivot);
            var to = (Vector)(p - pivot);
            if (!dragged && (compact ? ((Vector)delta).Length < 3 : delta == default)) return;
            dragged = true;
            var ratio = from.Length > CenterRadius ? to.Length / from.Length : Math.Exp((delta.X - delta.Y) / 120);
            var degrees = from.Length > CenterRadius ? (Math.Atan2(to.Y, to.X) - Math.Atan2(from.Y, from.X)) * 180 / Math.PI : delta.X;
            var next = Mode switch
            {
                GizmoMode.Rotate => initial with { Rotation = Math.Round(Math.IEEERemainder(initial.Rotation + degrees, 360), 2) },
                GizmoMode.Scale => initial with { Scale = Math.Clamp(Math.Round(initial.Scale * ratio, 2), .1, 4) },
                _ => initial with
                {
                    X = axis == 2 ? initial.X : Math.Clamp(initial.X + delta.X / Bounds.Width, -.5, .5),
                    Y = axis == 1 ? initial.Y : Math.Clamp(initial.Y + delta.Y / Bounds.Height, -.5, .5)
                }
            };
            owner.inspectorAppearance.Set(next);
            owner.OnAppearanceChanged(next);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (pointer != e.Pointer) return;
            ApplyDrag(e);
            Finish(true);
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Cancel();
        public void Cancel() => Finish(false);
        private void Finish(bool commit)
        {
            if (pointer is not { } held) return;
            pointer = null;
            if (held.Captured == this) held.Capture(null);
            owner.CompleteAppearanceGesture(commit);
            if (!commit) owner.inspectorAppearance.Set(initial);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key != Key.Escape || pointer is null) return;
            Cancel();
            e.Handled = true;
        }
    }
}
