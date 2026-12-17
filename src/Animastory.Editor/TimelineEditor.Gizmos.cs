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

    private Grid BuildGizmos(bool compact)
    {
        handles = new TransformHandles(this, compact) { ZIndex = int.MaxValue, IsVisible = false, Focusable = true };
        Avalonia.Automation.AutomationProperties.SetName(handles, "Preview transform");
        picture.Children.Add(handles);
        var tools = new Grid { ColumnDefinitions = new(compact ? "*,*,*,Auto" : "*,*,*"), ColumnSpacing = 4 };
        foreach (var (mode, icon, name) in new[]
        {
            (GizmoMode.Move, EditorIcon.Move, "Move (W)"), (GizmoMode.Rotate, EditorIcon.Rotate, "Rotate (E)"),
            (GizmoMode.Scale, EditorIcon.Scale, "Scale (R)")
        })
        {
            var button = Tool(icon, name);
            if (compact) button.MinHeight = 44;
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Click += (_, _) =>
            {
                SetGizmo(mode);
                if (compact) inspectorScroll.ScrollToHome();
            };
            modes.Add(mode, button);
            Grid.SetColumn(button, (int)mode);
            tools.Children.Add(button);
        }
        if (compact)
        {
            Grid.SetColumn(inspectorAppearance.Reset, 3);
            tools.Children.Add(inspectorAppearance.Reset);
        }
        else inspectorAppearance.Children.Insert(1, tools);
        SetGizmo(GizmoMode.Move);
        return tools;
    }

    internal void SetGizmo(GizmoMode mode)
    {
        handles.Cancel();
        handles.Mode = mode;
        if (handles.Compact) inspectorAppearance.Prioritize(mode);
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
        private Point origin, pivot, screenOrigin;
        private Vector gripX, gripY;
        private Vector? lastRadial;
        private double rotationDelta;
        private ClipAppearance initial;
        private Guid active;
        private enum Grip { None, Center, X, Y, Corner, Ring }
        private Grip grabbed;
        public GizmoMode Mode;
        public bool Compact => compact;
        private bool dragged;
        private double Radius => compact ? Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * .31, 42, 78)
            : Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * .20, 20, 58);
        private double HitRadius => compact ? 23 : 9;
        private double CenterRadius => compact ? 24 : 10;

        // Scale follows the layer's axes. Move follows screen axes. Pick an inward
        // direction at an edge, then keep it stable until the gesture is over.
        private (Vector X, Vector Y) Grips(Rect box, double rotation)
        {
            var center = box.Center;
            var (sin, cos) = Math.SinCos(Mode == GizmoMode.Scale ? rotation * Math.PI / 180 : 0);
            Vector Offset(Vector unit, double along, double across)
            {
                var area = new Rect(Bounds.Size).Deflate(HitRadius);
                if (compact && !area.Contains(center + unit * Radius) && Vector.Dot((Vector)(area.Center - center), unit) < 0)
                    unit = -unit;
                // Leave room between the axis tip and the two white corners on thin layers.
                var gap = compact ? 29 : 12;
                if (Mode == GizmoMode.Scale && across < gap && Math.Abs(along - Radius) < gap)
                {
                    if (area.Contains(center + unit * (along + gap))) return unit * (along + gap);
                    if (along - gap >= CenterRadius * 1.65) return unit * (along - gap);
                }
                return unit * Radius;
            }
            return (Offset(new Vector(cos, sin), box.Width / 2, box.Height / 2),
                Offset(new Vector(sin, -cos), box.Height / 2, box.Width / 2));
        }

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
                var factor = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
                var width = size.Width * factor * a.ScaleX;
                var height = size.Height * factor * a.ScaleY;
                var center = new Point((.5 + a.X) * Bounds.Width, (.5 + a.Y) * Bounds.Height);
                yield return (t, clip, new Rect(center.X - width / 2, center.Y - height / 2, width, height));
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
                var rotation = owner.AppearanceFor(clip).Rotation;
                Point Corner(Point p) => Rotate(p, center, rotation);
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
                var (dx, dy) = pointer is not null ? (gripX, gripY) : Grips(box, rotation);
                var x = center + dx;
                var y = center + dy;
                if (Mode == GizmoMode.Rotate)
                {
                    if (compact) dc.DrawEllipse(null, Halo, center, r, r);
                    dc.DrawEllipse(null, compact ? Ring : Outline, center, r, r);
                    var grip = Rotate(center + new Vector(r, 0), center, rotation);
                    dc.DrawLine(Outline, center, grip);
                    var handleSize = compact ? 10 : 5;
                    dc.DrawEllipse(Brushes.White, Rim, grip, handleSize, handleSize);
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
                            dc.DrawLine(h, x, x + new Vector(-Math.Sign(dx.X) * length, width * sign));
                            dc.DrawLine(v, y, y + new Vector(width * sign, -Math.Sign(dy.Y) * length));
                        }
                    }
                    if (compact) Axes(Halo, Halo);
                    Axes(horizontal, vertical);
                    if (Mode == GizmoMode.Scale)
                    {
                        Square(x, horizontal.Brush!);
                        Square(y, vertical.Brush!);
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
            screenOrigin = e.GetPosition(TopLevel.GetTopLevel(this));
            var layers = VisibleLayers().ToArray();
            // The selected layer's handles remain grabbable over another layer.
            var target = layers.FirstOrDefault(l => l.Clip.Id == owner.selected);
            grabbed = target.Clip is null ? Grip.None : HitTestGrip(origin, target.Box, owner.AppearanceFor(target.Clip).Rotation);
            if (grabbed == Grip.None)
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
            lastRadial = v;
            rotationDelta = 0;
            (gripX, gripY) = Grips(target.Box, initial.Rotation);
            pointer = e.Pointer;
            pointer.Capture(this);
            owner.BeginAppearanceGesture();
            e.Handled = true;
        }

        private Grip HitTestGrip(Point p, Rect box, double degrees)
        {
            var v = (Vector)(p - box.Center);
            if (Mode == GizmoMode.Rotate)
                return v.Length < CenterRadius ? Grip.Center : Math.Abs(v.Length - Radius) < HitRadius ? Grip.Ring : Grip.None;
            var (x, y) = Grips(box, degrees);
            var u = Vector.Dot(v, x) / x.Length;
            var w = Vector.Dot(v, y) / y.Length;
            if (Mode == GizmoMode.Scale)
            {
                // Prefer the nearest drawn grip over a shaft's larger invisible touch area.
                var corner = new Vector(Math.Abs(u) - box.Width / 2, Math.Abs(w) - box.Height / 2);
                if (corner.Length <= HitRadius && corner.Length < v.Length &&
                    corner.Length < (v - x).Length && corner.Length < (v - y).Length) return Grip.Corner;
            }
            if (v.Length < CenterRadius) return Grip.Center;
            bool Along(double along, double across, double length) => along > 0 && along < length + HitRadius &&
                Math.Abs(across) < HitRadius && Math.Abs(across) < along;
            return Along(u, w, x.Length) ? Grip.X : Along(w, u, y.Length) ? Grip.Y : Grip.None;
        }

        protected override void OnPointerMoved(PointerEventArgs e) => ApplyDrag(e);

        private void ApplyDrag(PointerEventArgs e)
        {
            if (e.Pointer != pointer || owner.selected != active || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            // Selecting a layer can resize the preview under the finger.
            var delta = (Vector)(e.GetPosition(TopLevel.GetTopLevel(this)) - screenOrigin);
            var p = origin + delta;
            var from = (Vector)(origin - pivot);
            var to = (Vector)(p - pivot);
            if (!dragged && (compact ? delta.Length < 3 : delta == default)) return;
            dragged = true;
            ClipAppearance Resize()
            {
                // A perpendicular movement must not change the dimension being dragged.
                if (grabbed is Grip.X or Grip.Y)
                {
                    var direction = grabbed == Grip.X ? gripX : gripY;
                    var factor = Vector.Dot(to, direction) / Vector.Dot(from, direction);
                    double Stretch(double value) => Math.Clamp(Math.Round(value * factor, 2), .1, 4);
                    return grabbed == Grip.X ? initial.WithScale(Stretch(initial.ScaleX), initial.ScaleY)
                        : initial.WithScale(initial.ScaleX, Stretch(initial.ScaleY));
                }
                var ratio = grabbed == Grip.Corner || from.Length > CenterRadius
                    ? to.Length / from.Length : Math.Exp((delta.X - delta.Y) / 120);
                ratio = Math.Clamp(ratio, .1 / Math.Min(initial.ScaleX, initial.ScaleY), 4 / Math.Max(initial.ScaleX, initial.ScaleY));
                return initial.WithScale(Math.Round(initial.ScaleX * ratio, 4), Math.Round(initial.ScaleY * ratio, 4));
            }
            var next = Mode switch
            {
                GizmoMode.Rotate => initial with { Rotation = RotationAt(from, to, delta) },
                GizmoMode.Scale => Resize(),
                _ => initial with
                {
                    X = grabbed == Grip.Y ? initial.X : Math.Clamp(initial.X + delta.X / Bounds.Width, -.5, .5),
                    Y = grabbed == Grip.X ? initial.Y : Math.Clamp(initial.Y + delta.Y / Bounds.Height, -.5, .5)
                }
            };
            owner.inspectorAppearance.Set(next);
            owner.OnAppearanceChanged(next);
            e.Handled = true;
        }

        private double RotationAt(Vector from, Vector to, Vector delta)
        {
            if (from.Length <= CenterRadius) rotationDelta = delta.X;
            // Inside the pivot a few pixels of touch noise can turn into a half turn.
            // Keep the last angle there and reacquire a direction on exit.
            else if (to.Length <= CenterRadius) lastRadial = null;
            else
            {
                if (lastRadial is { } previous)
                {
                    var cross = previous.X * to.Y - previous.Y * to.X;
                    rotationDelta += Math.Atan2(cross, Vector.Dot(previous, to)) * 180 / Math.PI;
                }
                lastRadial = to;
            }
            return Math.Round(Math.IEEERemainder(initial.Rotation + rotationDelta, 360), 2);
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
