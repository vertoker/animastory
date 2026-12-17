using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

internal sealed class TimelineSurface : Control
{
    internal const int RulerHeight = 30;
    internal const int TrackHeight = 53;
    private static readonly IBrush Video = EditorTheme.AccentSurface;
    private static readonly IBrush Audio = EditorTheme.Selection;
    private static readonly IBrush ClipLabelBackground = Brush.Parse("#D9161616");
    private static readonly Pen GridLine = new(EditorTheme.Surface);
    private static readonly Pen Wave = new(EditorTheme.Muted);
    private static readonly Pen MutedWave = new(Brush.Parse("#69727B"));
    private static readonly Geometry MutedClipGlyph = EditorIcons.Data(EditorIcon.Muted);
    private static readonly Pen Selected = new(EditorTheme.Accent, 2);
    private static readonly Pen Hovered = new(Brush.Parse("#708A98A4"));
    private static readonly Pen InvalidDrop = new(Brush.Parse("#E58A8A"), 2);
    private static readonly Pen RulerGuide = new(Brush.Parse("#84BFCBD6"));
    private static readonly Cursor ScrubCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor SelectCursor = new(StandardCursorType.Hand);
    private static readonly long[] RulerSteps = [250, 500, 1000, 2000, 5000, 10000, 30000, 60000, 300000, 900000, 3600000, 86400000];

    private Point pressed;
    private IPointer? pressedPointer;
    private DispatcherTimer? holdTimer;
    private bool contextOpened;
    private bool shortControlPressed;
    private IPointer? rulerDrag;
    private long scrubPosition;
    private Guid? hoveredClip;
    private long? hoveredTime;
    private TimelineClip? pressedClip;
    private TimelineClip? draggedClip;
    private double dragAnchorMs;
    private double pressedViewStart;
    private long dragStart;
    private TimelineTrack? dragTrack;
    private bool dragValid;
    internal long? SnapGuide { get; private set; }
    private static readonly Pen Aligned = new(Brushes.White, 1.5);
    private static readonly Pen TouchGlyph = new(EditorTheme.Text, 1.6);
    private static readonly IBrush OverwriteShade = Brush.Parse("#B6984040");
    private bool? hoverLeft, trimLeft;
    private TimelineClip? resized;
    internal IReadOnlyList<TimelineClip> DropPreview { get; private set; } = [];
    internal TimelineClip? TimingGhost { get; private set; }
    internal void PreviewTiming(TimelineClip? clip)
    {
        TimingGhost = clip;
        ShowDrop(clip is null ? [] : [clip]);
    }

    internal bool Snapping { get; set; } = true;
    internal bool TouchEditing { get; init; }
    internal void ShowDrop(IReadOnlyList<TimelineClip> clips)
    {
        DropPreview = clips;
        InvalidateVisual();
    }

    internal (TimelineTrack Track, long Start)? DropAt(Point p)
    {
        if (p.X < ViewStart || p.X >= ViewStart + ViewWidth || p.Y >= RulerTop + ViewHeight ||
            TrackAt(p.Y) is not { } track || PixelsPerMs <= 0) return null;
        var time = (long)Math.Round(p.X / PixelsPerMs);
        return (track, Snap(track.Id, time, 0));
    }

    internal long Snap(Guid track, long start, long length, Guid? exclude = null) =>
        SnapToEdge(track, start, length, exclude, false, out _);

    private long SnapToEdge(Guid track, long start, long length, Guid? exclude, bool touch, out long? guide, double? sensitivity = null)
    {
        guide = null;
        if (!Snapping || PixelsPerMs <= 0) return start;
        var tolerance = Math.Min(touch ? 1200 : 500, (long)Math.Ceiling((touch ? 12 : 7) / (sensitivity ?? PixelsPerMs)));
        var best = tolerance + 1;
        var result = start;
        long? aligned = null;
        Consider(start);
        if (length > 0) Consider(start + length);
        guide = aligned;
        return result;

        void Consider(long edge)
        {
            foreach (var other in Document.TrackRange(track, Math.Max(0, edge - tolerance - 1), edge + tolerance + 1))
            {
                if (other.Id == exclude) continue;
                Candidate(other.StartMs, edge);
                Candidate(other.EndMs, edge);
            }
        }
        void Candidate(long boundary, long edge)
        {
            var delta = boundary - edge;
            if (Math.Abs(delta) >= best || start + delta < 0 || start + delta > TimelineDocument.MaxTimeMs - length) return;
            best = Math.Abs(delta);
            result = start + delta;
            aligned = boundary;
        }
    }
    public TimelineDocument Document { get; set; } = new();
    public IReadOnlyList<TimelineTrack> Rows { get; set; } = [];
    public IReadOnlyDictionary<string, MediaPreview> Previews { get; init; } = new Dictionary<string, MediaPreview>();
    public Guid? Selection { get; set; }
    public double PixelsPerMs { get; set; } = .08;
    public double ViewStart { get; set; }
    public double ViewWidth { get; set; }
    public double RulerTop { get; set; }
    public double ViewHeight { get; set; }
    public event Action<long, TimelineClip?, TimelineTrack?>? Picked;
    public event Action<long, bool>? Scrubbed;
    internal event Action<double>? EdgePan;
    internal bool IsDraggingClip => draggedClip is not null;
    internal event Action? DragActivityChanged;
    internal bool IsScrubbing => rulerDrag is not null;
    internal bool HasRulerGuide => hoveredTime is not null;
    public event Action<long, TimelineClip, TimelineTrack>? ClipContextRequested;
    public event Action<TimelineClip, Guid, long>? ClipMoveRequested;
    public event Action<TimelineClip, bool, long>? ClipResizeRequested;

    public bool IsAssetVisible(string fileName)
    {
        if (!double.IsFinite(PixelsPerMs) || PixelsPerMs <= 0) return false;
        var left = Math.Max(0, ViewStart);
        var right = Math.Min(Bounds.Width, left + (ViewWidth > 0 ? ViewWidth : Bounds.Width));
        var (start, end) = VisibleTime(left, right);
        var (first, last) = VisibleRows();
        for (var row = first; row < last; row++)
            foreach (var clip in Document.TrackRange(Rows[row].Id, start, end))
                if (clip.Asset.FileName == fileName) return true;
        return false;
    }

    public HashSet<string> VisibleAssetNames()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (!double.IsFinite(PixelsPerMs) || PixelsPerMs <= 0) return result;
        var left = Math.Max(0, ViewStart);
        var width = ViewWidth > 0 ? ViewWidth : Bounds.Width > 0 ? Bounds.Width : 1000;
        var (start, end) = VisibleTime(left, left + width);
        var (first, last) = VisibleRows(initialViewport: true);
        for (var row = first; row < last; row++)
            foreach (var clip in Document.TrackRange(Rows[row].Id, start, end))
                result.Add(clip.Asset.FileName);
        return result;
    }

    private (int First, int Last) VisibleRows(bool initialViewport = false)
    {
        var first = Math.Clamp((int)Math.Floor((RulerTop - RulerHeight) / TrackHeight), 0, Rows.Count);
        var height = ViewHeight > 0 ? ViewHeight : initialViewport ? 278 : 0;
        var last = height > 0
            ? Math.Clamp((int)Math.Ceiling((RulerTop + height - RulerHeight) / TrackHeight), 0, Rows.Count)
            : Rows.Count;
        return (first, last);
    }

    private (long Start, long End) VisibleTime(double left, double right)
    {
        var maxTime = 1000L * TimelineDocument.MaxTimeMs;
        // Clips are at least one pixel wide even when zoomed far out.
        return ((long)Math.Clamp(Math.Floor((left - 1) / PixelsPerMs), 0, maxTime),
            (long)Math.Clamp(Math.Ceiling(right / PixelsPerMs), 0, maxTime + 1));
    }

    public Control CreateRulerInput() => new RulerInput(this)
    {
        Background = Brushes.Transparent,
        Height = RulerHeight,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        Cursor = ScrubCursor
    };

    public override void Render(DrawingContext context)
    {
        if (!double.IsFinite(PixelsPerMs) || PixelsPerMs <= 0) return;
        var left = Math.Max(0, ViewStart);
        var right = Math.Min(Bounds.Width, left + (ViewWidth > 0 ? ViewWidth : Bounds.Width));
        if (right <= left) return;
        context.FillRectangle(EditorTheme.Lane, new Rect(left, 0, right - left, Bounds.Height));
        var (firstRow, lastRow) = VisibleRows();
        for (var row = firstRow; row <= lastRow; row++)
        {
            var y = RulerHeight + row * TrackHeight;
            context.DrawLine(GridLine, new Point(left, y), new Point(right, y));
        }

        var (visibleStart, visibleEnd) = VisibleTime(left, right);
        for (var row = firstRow; row < lastRow; row++)
        foreach (var clip in Document.TrackRange(Rows[row].Id, visibleStart, visibleEnd))
        {
            using var shade = context.PushOpacity(clip.Id == TimingGhost?.Id || clip.Id == draggedClip?.Id ? .25 : 1);
            var x = clip.StartMs * PixelsPerMs;
            var width = Math.Max(1, clip.LengthMs * PixelsPerMs - 1);
            if (x + width < left || x > right) continue;
            var video = clip.Asset.Kind == MediaKind.Video;
            var muted = clip.Asset.HasAudio && clip.AudioMuted;
            var top = RulerHeight + row * TrackHeight + 3;
            const int height = TrackHeight - 6;
            var rect = new Rect(x, top, width, height);
            context.DrawRectangle(video ? Video : Audio, null, rect, 7, 7);
            using (context.PushClip(new RoundedRect(rect, 7)))
            {
                if (Previews.TryGetValue(clip.Asset.FileName, out var preview))
                {
                    if (video && preview.Frames.Count > 0)
                    {
                        const int cell = 48;
                        var frameHeight = preview.Peaks.Length > 0 ? height - 12 : height;
                        for (var pixel = Math.Max(0, Math.Floor((left - x) / cell) * cell); pixel < width && x + pixel < right; pixel += cell)
                        {
                            var source = clip.InMs + Math.Min(width, pixel + cell / 2d) / PixelsPerMs;
                            var index = (int)Math.Clamp(source * preview.Frames.Count / clip.Asset.DurationMs, 0, preview.Frames.Count - 1);
                            var frame = preview.Frames[index];
                            var size = new Size(cell, frameHeight);
                            var scale = Math.Max(size.Width / frame.Size.Width, size.Height / frame.Size.Height);
                            var crop = new Size(size.Width / scale, size.Height / scale);
                            var origin = new Point((frame.Size.Width - crop.Width) / 2, (frame.Size.Height - crop.Height) / 2);
                            context.DrawImage(frame, new Rect(origin, crop), new Rect(x + pixel, top, cell, frameHeight));
                        }
                    }
                    if (preview.Peaks.Length > 0)
                    {
                        var center = video ? rect.Bottom - 6 : rect.Center.Y + 5;
                        var amplitude = video ? 5 : 12;
                        for (var pixel = Math.Max(0, Math.Floor((left - x) / 3) * 3); pixel < width && x + pixel < right; pixel += 3)
                        {
                            var start = clip.InMs + pixel / PixelsPerMs;
                            var first = (int)Math.Clamp(start * preview.Peaks.Length / clip.Asset.DurationMs, 0, preview.Peaks.Length - 1);
                            var last = (int)Math.Clamp((start + 3 / PixelsPerMs) * preview.Peaks.Length / clip.Asset.DurationMs, first, preview.Peaks.Length - 1);
                            var peak = 0f;
                            for (var bin = first; bin <= last; bin++) peak = Math.Max(peak, preview.Peaks[bin]);
                            var bar = MathF.Sqrt(peak) * amplitude;
                            context.DrawLine(muted ? MutedWave : Wave, new Point(x + pixel, center - bar), new Point(x + pixel, center + bar));
                        }
                    }
                }

                if (x + width - Math.Max(left, x) > 24)
                {
                    var labelX = Math.Max(left, x) + 5;
                    var labelEnd = Math.Min(x + width, right) - 2;
                    if (TouchEditing && clip.Id == Selection && draggedClip is null && clip.LengthMs * PixelsPerMs >= 60)
                    {
                        var grips = TouchGrips(clip);
                        labelX = Math.Max(labelX, grips.Start + 8);
                        labelEnd = Math.Min(labelEnd, grips.End - 8);
                    }
                    var labelWidth = labelEnd - labelX;
                    if (labelWidth > 0)
                    {
                        using var labelClip = context.PushClip(new Rect(labelX, top + 2, labelWidth, 17));
                        var text = CreateText(clip.Asset.Name, Brushes.White);
                        var inset = muted ? 16 : 0;
                        context.FillRectangle(ClipLabelBackground, new Rect(labelX, top + 2, Math.Min(labelWidth, text.Width + inset + 6), 17), 3);
                        context.DrawText(text, new Point(labelX + inset + 3, top + 3));
                        if (muted)
                        {
                            using var glyphTransform = context.PushTransform(Matrix.CreateScale(.55, .55) * Matrix.CreateTranslation(labelX + 3, top + 4));
                            context.DrawGeometry(EditorTheme.DangerText, null, MutedClipGlyph);
                        }
                    }
                }
            }
            if (Rows[row].Disabled) context.DrawRectangle(DisabledShade, null, rect, 7, 7);
            if (clip.Id == Selection)
            {
                if (rect.Width >= 4) context.DrawRectangle(null, Selected, rect.Deflate(1), 6, 6);
                else context.DrawLine(Selected, new Point(rect.Center.X, rect.Top + 1), new Point(rect.Center.X, rect.Bottom - 1));
            }
            else if (clip.Id == hoveredClip) context.DrawRectangle(null, Hovered, rect.Deflate(0.5), 6, 6);
            if (clip.Id == hoveredClip && hoverLeft is bool handle && pressedPointer is null)
                context.FillRectangle(EditorTheme.Accent, new Rect(handle ? rect.X : rect.Right - 4, rect.Y + 2, 4, rect.Height - 4), 2);
        }

        if (TouchEditing && Selection is Guid id && draggedClip is null && Document.FindClip(id) is { } selected)
        {
            var track = Document.TrackFor(selected);
            for (var row = firstRow; row < lastRow; row++)
            {
                if (Rows[row].Id != track) continue;
                var (start, end) = TouchGrips(selected);
                var y = RulerHeight + (row + .5) * TrackHeight;
                if (ShortClipControls(selected, y) is { } controls)
                {
                    DrawShortClipControls(context, selected, controls);
                    break;
                }
                void DrawGrip(double center)
                {
                    if (center < left || center > right) return;
                    context.FillRectangle(EditorTheme.Accent, new Rect(center - 6, y - 19, 12, 38), 4);
                    context.FillRectangle(EditorTheme.Lane, new Rect(center - 1.5, y - 8, 3, 16), 1.5f);
                }
                DrawGrip(start);
                DrawGrip(end);
                break;
            }
        }

        foreach (var drop in DropPreview)
        {
            var row = -1;
            for (var i = 0; i < Rows.Count; i++) if (Rows[i].Id == drop.TrackId) { row = i; break; }
            if (row < 0 || drop.EndMs * PixelsPerMs < left || drop.StartMs * PixelsPerMs > right) continue;
            var box = new Rect(drop.StartMs * PixelsPerMs, RulerHeight + row * TrackHeight + 3,
                Math.Max(1, drop.LengthMs * PixelsPerMs), TrackHeight - 6);
            context.DrawRectangle(EditorTheme.AccentSurface, Selected, box, 4, 4);
            using var clipBox = context.PushClip(box);
            context.DrawText(CreateText(drop.Asset.Name, Brushes.White), box.TopLeft + new Vector(5, 5));
            context.DrawText(CreateText(FormatTime(drop.StartMs), EditorTheme.Text), box.TopLeft + new Vector(5, 23));
        }
        if (draggedClip is { } dragging && dragTrack is { } target)
        {
            var row = -1;
            for (var index = 0; index < Rows.Count; index++)
                if (Rows[index].Id == target.Id) { row = index; break; }
            if (row >= 0)
            {
                var ghost = new Rect(dragStart * PixelsPerMs, RulerHeight + row * TrackHeight + 3,
                    Math.Max(1, (resized ?? dragging).LengthMs * PixelsPerMs - 1), TrackHeight - 6);
                context.DrawRectangle(dragValid ? EditorTheme.AccentSurface : EditorTheme.Danger,
                    dragValid ? Selected : InvalidDrop, ghost, 7, 7);
                if (dragValid && trimLeft is null)
                {
                    // The actual edit overwrites only the intersections on the destination lane.
                    using var clipBox = context.PushClip(new RoundedRect(ghost, 7));
                    var end = dragStart + dragging.LengthMs;
                    foreach (var other in Document.TrackRange(target.Id, Math.Max(visibleStart, dragStart), Math.Min(visibleEnd, end)))
                    {
                        if (other.Id == dragging.Id) continue;
                        var a = Math.Max(other.StartMs, dragStart) * PixelsPerMs;
                        var b = Math.Min(other.EndMs, end) * PixelsPerMs;
                        if (b > a) context.FillRectangle(OverwriteShade, new Rect(a, ghost.Y, b - a, ghost.Height));
                    }
                }
                if (ghost.Width >= 65 && pressedPointer?.Type != PointerType.Touch)
                {
                    using var labelClip = context.PushClip(ghost.Deflate(4));
                    var value = trimLeft == false && resized is not null ? resized.EndMs : dragStart;
                    context.DrawText(CreateText(FormatTime(value), Brushes.White), new Point(Math.Max(left, ghost.X) + 6, ghost.Y + 4));
                }
            }
        }
        DrawRuler(context, left, right);
        if (dragValid && draggedClip is not null)
        {
            var time = SnapGuide ?? (trimLeft == false && resized is not null ? resized.EndMs : dragStart);
            var x = time * PixelsPerMs;
            if (SnapGuide.HasValue)
                context.DrawLine(Aligned, new Point(x, RulerTop), new Point(x, RulerTop + ViewHeight));
            if (SnapGuide.HasValue || pressedPointer?.Type == PointerType.Touch)
            {
                var text = CreateText(FormatTime(time), SnapGuide.HasValue ? EditorTheme.Lane : Brushes.White);
                var width = text.Width + 12;
                var labelX = Math.Clamp(x - width / 2, left, Math.Max(left, right - width));
                context.FillRectangle(SnapGuide.HasValue ? Brushes.White : EditorTheme.AccentSurface,
                    new Rect(labelX, RulerTop + 3, width, RulerHeight - 6), 4);
                context.DrawText(text, new Point(labelX + 6, RulerTop + (RulerHeight - text.Height) / 2));
            }
        }
        if (hoveredTime is long guideTime && rulerDrag is null)
        {
            var x = guideTime * PixelsPerMs;
            if (x >= left && x <= right) context.DrawLine(RulerGuide, new Point(x, RulerTop), new Point(x, Bounds.Height));
        }
    }

    private static readonly IBrush DisabledShade = Brush.Parse("#99181818");

    internal sealed class PlayheadOverlay(TimelineSurface surface) : Control
    {
        private static readonly Pen Line = new(EditorTheme.Accent, 2);
        public long Position { get; set; }
        public override void Render(DrawingContext context)
        {
            var x = Position * surface.PixelsPerMs;
            var left = Math.Max(0, surface.ViewStart);
            var right = Math.Min(Bounds.Width, left + (surface.ViewWidth > 0 ? surface.ViewWidth : Bounds.Width));
            if (x < left || x > right || !double.IsFinite(x)) return;
            var top = surface.RulerTop + (surface.IsDraggingClip ? RulerHeight : 0);
            context.DrawLine(Line, new Point(x, top), new Point(x, Bounds.Height));
            context.FillRectangle(EditorTheme.Accent,
                new Rect(Math.Max(0, x - 4), top, 8, surface.rulerDrag is null ? 5 : 8), 2);
        }
    }

    private void DrawRuler(DrawingContext context, double left, double right)
    {
        if (!double.IsFinite(PixelsPerMs) || PixelsPerMs <= 0) return;
        var bottom = RulerTop + RulerHeight;
        context.FillRectangle(EditorTheme.Lane, new Rect(left, RulerTop, right - left, RulerHeight));
        context.DrawLine(GridLine, new Point(left, bottom), new Point(right, bottom));
        var step = RulerSteps.FirstOrDefault(value => value * PixelsPerMs >= 75, RulerSteps[^1]);
        var maxTicks = (int)Math.Min(int.MaxValue, Math.Ceiling((right - left) / 55) + 2);
        for (var time = (long)(left / PixelsPerMs / step) * step; time * PixelsPerMs < right && maxTicks-- > 0; time += step)
        {
            var x = time * PixelsPerMs;
            context.DrawLine(GridLine, new Point(x, RulerTop + 21), new Point(x, bottom));
            var label = CreateText(FormatTime(time), EditorTheme.Muted);
            if (x + 5 >= left && x + 5 + label.Width <= right)
                context.DrawText(label, new Point(x + 5, RulerTop + 3));
        }
    }

    private static FormattedText CreateText(string text, IBrush color) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, color);

    // Stored times have millisecond resolution. Round the boundary up to the first ms of the frame.
    internal static long FrameStart(long ms, int step) => (Math.Max(0L, ms * 30 / 1000 + step) * 1000 + 29) / 30;

    public static string FormatTime(long ms, bool fractions = true)
    {
        var time = TimeSpan.FromMilliseconds(ms);
        var minutes = (int)time.TotalMinutes;
        var clock = minutes >= 60 ? $"{minutes / 60:00}:{time.Minutes:00}:{time.Seconds:00}" : $"{minutes:00}:{time.Seconds:00}";
        return fractions ? $"{clock}.{time.Milliseconds * 30 / 1000:00}" : clock;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (pressedPointer is not null || rulerDrag is not null) return;
        if (point.Properties.IsRightButtonPressed)
        {
            if (e.Pointer.Type == PointerType.Mouse) Focus();
            OpenContext(point.Position);
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed || pressedPointer is not null) return;
        if (e.Pointer.Type == PointerType.Mouse) Focus();
        pressed = point.Position;
        pressedViewStart = ViewStart;
        pressedPointer = e.Pointer;
        contextOpened = false;
        pressedClip = null;
        trimLeft = null;
        var shortControl = false;
        if (TrackAt(pressed.Y) is { } track)
        {
            if (e.Pointer.Type == PointerType.Mouse)
            {
                pressedClip = Document.At(track.Id, TimeAt(pressed.X));
                if (pressedClip is not null) trimLeft = Handle(pressedClip, pressed.X);
            }
            else if (TouchEditing && Selection is Guid id && Document.FindClip(id) is { } selected &&
                     Document.TrackFor(selected) == track.Id)
            {
                // Swiping anywhere else still belongs to the two timeline scroll viewers.
                var (start, end) = TouchGrips(selected);
                var zone = Math.Min(16, (end - start) / 3);
                var row = (int)(pressed.Y - RulerHeight) / TrackHeight;
                var rowCenter = RulerHeight + (row + .5) * TrackHeight;
                if (ShortClipControls(selected, rowCenter) is { } controls)
                {
                    shortControl = controls.Contains(pressed);
                    if (shortControl)
                    {
                        var cell = (pressed.X - controls.Left) / (controls.Width / 3);
                        trimLeft = cell < 1 ? true : cell >= 2 ? false : null;
                    }
                }
                else if (start >= ViewStart && Math.Abs(pressed.X - start) <= zone) trimLeft = true;
                else if (end <= ViewStart + ViewWidth && Math.Abs(pressed.X - end) <= zone) trimLeft = false;
                if (shortControl || trimLeft.HasValue || Document.At(track.Id, TimeAt(pressed.X))?.Id == id)
                {
                    pressedClip = selected;
                    e.PreventGestureRecognition();
                    e.Handled = true;
                }
            }
            if (pressedClip is not null)
            {
                dragAnchorMs = pressed.X / PixelsPerMs - pressedClip.StartMs;
                e.Pointer.Capture(this);
            }
        }
        shortControlPressed = shortControl;
        if (e.Pointer.Type == PointerType.Touch && !shortControl && trimLeft is null)
        {
            holdTimer?.Stop();
            holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            holdTimer.Tick += (_, _) =>
            {
                holdTimer.Stop();
                if (pressedPointer is null) return;
                contextOpened = OpenContext(pressed);
            };
            holdTimer.Start();
        }
    }

    private void StartDrag(IPointer pointer, Point position)
    {
        if (contextOpened || pointer != pressedPointer || draggedClip is not null) return;
        var threshold = pointer.Type == PointerType.Touch ? (trimLeft is null ? 8 : 6) : (trimLeft is null ? 5 : 3);
        if (Math.Abs(position.X - pressed.X) < threshold && Math.Abs(position.Y - pressed.Y) < 10) return;
        holdTimer?.Stop();
        draggedClip = pressedClip;
        if (draggedClip is not null) DragActivityChanged?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var position = e.GetPosition(this);
        StartDrag(e.Pointer, position);
        if (e.Pointer == pressedPointer && draggedClip is not null)
        {
            UpdateDrag(position);
            if (dragValid && ViewWidth > 0 && Math.Abs(position.X - pressed.X) > 8)
                PanAt(new Point(position.X - ViewStart, position.Y), ViewWidth);
            else StopEdgePan();
        }
        if (e.Pointer.Type == PointerType.Mouse) UpdateHover(position);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased) return;
        var point = e.GetPosition(this);
        if (e.Pointer == pressedPointer)
        {
            holdTimer?.Stop();
            // Android can deliver the first point outside the tap slop on release.
            StartDrag(e.Pointer, point);
            if (draggedClip is not null)
            {
                UpdateDrag(point);
                var clip = draggedClip;
                var track = dragTrack;
                var start = dragStart;
                var valid = dragValid;
                var edge = trimLeft;
                var change = resized;
                CancelClipDrag(e.Pointer);
                if (valid && edge is bool left && change is not null && change != clip)
                    ClipResizeRequested?.Invoke(clip, left, left ? change.StartMs : change.EndMs);
                else if (edge is null && valid && track is not null && (track.Id != Document.TrackFor(clip) || start != clip.StartMs))
                    ClipMoveRequested?.Invoke(clip, track.Id, start);
                e.Handled = true;
                return;
            }
            var tappedGrip = e.Pointer.Type == PointerType.Touch &&
                (trimLeft.HasValue || shortControlPressed);
            pressedPointer = null;
            pressedClip = null;
            shortControlPressed = false;
            trimLeft = null;
            e.Pointer.Capture(null);
            if (!tappedGrip && !contextOpened && Math.Abs(point.X - pressed.X) < 10 && Math.Abs(point.Y - pressed.Y) < 10)
                Pick(point, e.Pointer.Type == PointerType.Touch);
        }
        if (e.Pointer.Type == PointerType.Mouse) UpdateHover(point);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == pressedPointer) CancelClipDrag(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pressedPointer is not null && draggedClip is not null)
        {
            CancelClipDrag(pressedPointer);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void CancelClipDrag(IPointer? pointer)
    {
        var wasDragging = IsDraggingClip;
        if (pressedPointer is not null) StopEdgePan();
        pressedPointer = null;
        pressedClip = null;
        shortControlPressed = false;
        draggedClip = null;
        trimLeft = null;
        resized = null;
        dragTrack = null;
        dragValid = false;
        SnapGuide = null;
        holdTimer?.Stop();
        pointer?.Capture(null);
        if (wasDragging) DragActivityChanged?.Invoke();
        InvalidateVisual();
    }

    internal void CancelPendingDrag() => CancelClipDrag(pressedPointer);

    private void UpdateDrag(Point point)
    {
        if (draggedClip is not { } clip) return;
        SnapGuide = null;
        var touch = pressedPointer?.Type == PointerType.Touch;
        var left = ViewStart;
        var right = left + (ViewWidth > 0 ? ViewWidth : Bounds.Width);
        var bottom = ViewHeight > 0 ? RulerTop + ViewHeight : Bounds.Height;
        if (trimLeft is bool trimming)
        {
            dragTrack = Rows.FirstOrDefault(t => t.Id == Document.TrackFor(clip));
            var margin = touch ? 24 : 0;
            dragValid = dragTrack is not null && point.X >= left - margin && point.X <= right + margin &&
                point.Y >= RulerTop && point.Y <= bottom &&
                Document.FindClip(clip.Id) == clip;
            if (dragValid)
            {
                var scroll = ViewStart - pressedViewStart;
                var sensitivity = shortControlPressed ? Math.Max(PixelsPerMs, Math.Min(.8, 48d / clip.LengthMs)) : PixelsPerMs;
                var delta = (long)Math.Round((point.X - pressed.X - scroll) / sensitivity + scroll / PixelsPerMs);
                var requested = (trimming ? clip.StartMs : clip.EndMs) + delta;
                var time = SnapToEdge(Document.TrackFor(clip), Math.Max(0, requested), 0, clip.Id, touch, out var aligned, sensitivity);
                if (touch)
                {
                    // Keep at least one output frame. Existing sub-frame clips can still be extended.
                    var minimum = Math.Min(clip.LengthMs, FrameStart(0, 1));
                    time = trimming ? Math.Min(time, clip.EndMs - minimum) : Math.Max(time, clip.StartMs + minimum);
                }
                resized = Document.ResizeEdge(clip, trimming, time);
                if (aligned == (trimming ? resized.StartMs : resized.EndMs)) SnapGuide = aligned;
                dragStart = resized.StartMs;
            }
            InvalidateVisual();
            return;
        }
        dragTrack = point.X >= left && point.X < right && point.Y >= RulerTop + RulerHeight && point.Y < bottom
            ? TrackAt(point.Y) : null;
        dragStart = (long)Math.Clamp(Math.Round(point.X / PixelsPerMs - dragAnchorMs), 0, TimelineDocument.MaxTimeMs - clip.LengthMs);
        if (dragTrack is { } original && original.Id == Document.TrackFor(clip) && dragStart == clip.StartMs)
        {
            dragValid = Document.CanMove(clip.Id, dragStart, original.Id);
            InvalidateVisual();
            return;
        }
        if (dragTrack is { } lane && lane.Kind == clip.Asset.Kind)
        {
            if (Snapping && touch && lane.Id != Document.TrackFor(clip) && Math.Abs(point.X - pressed.X) <= 8)
            {
                // Small sideways drift during a vertical move should not desync the shot.
                dragStart = clip.StartMs;
                SnapGuide = dragStart;
            }
            else
            {
                dragStart = SnapToEdge(lane.Id, dragStart, clip.LengthMs, clip.Id, touch, out var aligned);
                SnapGuide = aligned;
            }
        }
        dragValid = dragTrack is { } target && Document.CanPlace(clip.Id, dragStart, target.Id);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) => UpdateHover(new Point(-1, -1));

    private long TimeAt(double x) => (long)Math.Clamp(x / PixelsPerMs, 0, Document.DurationMs);

    private TimelineTrack? TrackAt(double y)
    {
        var row = y < RulerTop + RulerHeight ? -1 : (int)(y - RulerHeight) / TrackHeight;
        return row >= 0 && row < Rows.Count ? Rows[row] : null;
    }

    private void Scrub(double x, bool finished)
    {
        var time = TimeAt(x);
        scrubPosition = time == Document.DurationMs ? time : FrameStart(time, 0);
        Scrubbed?.Invoke(scrubPosition, finished);
    }

    private (double Start, double End) TouchGrips(TimelineClip clip)
    {
        var from = clip.StartMs * PixelsPerMs;
        var to = clip.EndMs * PixelsPerMs;
        // Move the grips outwards as the clip gets shorter. Leave its centre for moving.
        var inset = Math.Clamp((to - from - 60) / 2, -17, 8);
        return (Math.Max(6, from + inset), Math.Min(Bounds.Width - 6, to - inset));
    }

    private Rect? ShortClipControls(TimelineClip clip, double rowCenter)
    {
        var width = clip.LengthMs * PixelsPerMs;
        var start = clip.StartMs * PixelsPerMs;
        if (width >= 60 || ViewWidth <= 0 || start + width < ViewStart || start >= ViewStart + ViewWidth) return null;
        // Separate the edit targets without changing the clip's true timeline width.
        var controlsWidth = Math.Min(120, ViewWidth);
        var left = Math.Clamp(start + (width - controlsWidth) / 2, ViewStart, ViewStart + ViewWidth - controlsWidth);
        return new Rect(left, rowCenter - 6, controlsWidth, 30);
    }

    private void DrawShortClipControls(DrawingContext context, TimelineClip clip, Rect controls)
    {
        var x = Math.Clamp((clip.StartMs + clip.LengthMs / 2d) * PixelsPerMs, controls.Left, controls.Right);
        context.DrawLine(Selected, new Point(x, controls.Top - 12), new Point(x, controls.Top));
        context.DrawRectangle(EditorTheme.AccentSurface, Selected, controls.Deflate(1), 5, 5);
        var third = controls.Width / 3;
        context.DrawLine(TouchGlyph, new Point(controls.Left + third, controls.Top + 5), new Point(controls.Left + third, controls.Bottom - 5));
        context.DrawLine(TouchGlyph, new Point(controls.Right - third, controls.Top + 5), new Point(controls.Right - third, controls.Bottom - 5));
        var center = controls.Center;
        void Stroke(double x1, double y1, double x2, double y2) =>
            context.DrawLine(TouchGlyph, center + new Vector(x1, y1), center + new Vector(x2, y2));

        for (var sign = -1; sign <= 1; sign += 2)
        {
            var edge = sign * third;
            Stroke(edge, -5, edge - sign * 5, 0);
            Stroke(edge - sign * 5, 0, edge, 5);
        }
        for (var y = -5; y <= 5; y += 5)
        {
            Stroke(-3, y, -2, y);
            Stroke(2, y, 3, y);
        }
    }

    private bool? Handle(TimelineClip clip, double x)
    {
        var width = PixelsPerMs * clip.LengthMs;
        if (width < 10) return null;
        var hit = Math.Min(7, width * .26);
        if (x - clip.StartMs * PixelsPerMs <= hit) return true;
        if (clip.EndMs * PixelsPerMs - x <= hit) return false;
        return null;
    }

    private void UpdateHover(Point point)
    {
        var inside = point.X >= 0 && point.X < Bounds.Width && point.Y >= 0 && point.Y < Bounds.Height;
        var time = TimeAt(point.X);
        var target = inside && TrackAt(point.Y) is { } track ? Document.At(track.Id, time) : null;
        var clip = target?.Id;
        var handle = target is not null ? Handle(target, point.X) : null;
        var cursor = (pressedPointer is null ? handle : trimLeft) is not null ? ScrubCursor : clip.HasValue ? SelectCursor : null;
        if (Cursor != cursor) Cursor = cursor;
        if (clip == hoveredClip && handle == hoverLeft) return;
        hoverLeft = handle;
        hoveredClip = clip;
        InvalidateVisual();
    }

    private void SetRulerHover(long? time)
    {
        if (hoveredTime == time) return;
        hoveredTime = time;
        InvalidateVisual();
    }

    private bool OpenContext(Point point)
    {
        var time = TimeAt(point.X);
        var track = TrackAt(point.Y);
        var clip = track is null ? null : Document.At(track.Id, time);
        if (track is null || clip is null) return false;
        ClipContextRequested?.Invoke(time, clip, track);
        return true;
    }

    private void Pick(Point point, bool touch = false)
    {
        var time = TimeAt(point.X);
        var track = TrackAt(point.Y);
        var clip = track is null ? null : Document.At(track.Id, time);
        if (clip is null && touch && TouchEditing && track is not null)
        {
            var threshold = 5d;
            var best = double.PositiveInfinity;
            foreach (var candidate in Document.TrackRange(track.Id, TimeAt(point.X - threshold),
                         TimeAt(point.X + threshold) + 1))
            {
                if (candidate.LengthMs * PixelsPerMs > 18) continue;
                var distance = Math.Max(candidate.StartMs * PixelsPerMs - point.X, point.X - candidate.EndMs * PixelsPerMs);
                if (distance > threshold || distance >= best) continue;
                best = distance;
                clip = candidate;
            }
            if (clip is not null) time = clip.StartMs;
        }
        Picked?.Invoke(time, clip, track);
    }

    // Keep the pointer fixed relative to the viewport as the content moves under it.
    private readonly DispatcherTimer edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Point panAnchor;
    private int direction;
    private long lastTick;

    private void PanAt(Point point, double width)
    {
        panAnchor = point;
        var edge = Math.Min(22, width / 4);
        var next = point.X <= edge ? -1 : point.X >= width - edge ? 1 : 0;
        if (next == direction) return;
        StopEdgePan();
        if (next == 0 || EdgePan is null) return;
        direction = next;
        lastTick = Environment.TickCount64;
        edgeTimer.Tick += Advance;
        edgeTimer.Start();
    }

    private void Advance(object? sender, EventArgs args)
    {
        if (rulerDrag is null && draggedClip is null) { StopEdgePan(); return; }
        var now = Environment.TickCount64;
        var distance = 144 * Math.Clamp(now - lastTick, 0, 60) / 1000d;
        lastTick = now;
        var before = ViewStart;
        EdgePan?.Invoke(direction * distance);
        if (ViewStart == before) return;
        if (rulerDrag is not null) Scrub(ViewStart + panAnchor.X, finished: false);
        else UpdateDrag(new Point(ViewStart + panAnchor.X, panAnchor.Y));
    }

    private void StopEdgePan()
    {
        edgeTimer.Stop();
        edgeTimer.Tick -= Advance;
        direction = 0;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopEdgePan();
        CancelPendingDrag();
        base.OnDetachedFromVisualTree(e);
    }

    // Keep ruler touch input outside both ScrollViewers so their pan gestures can't capture a scrub.
    internal sealed class RulerInput(TimelineSurface surface) : Border
    {
        private void DragTo(double x)
        {
            var width = surface.ViewWidth > 0 ? Math.Min(surface.ViewWidth, Bounds.Width) : Bounds.Width;
            var pointerX = Math.Clamp(x, 0, width);
            surface.PanAt(new Point(pointerX, 0), width);
            surface.Scrub(surface.ViewStart + pointerX, finished: false);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed || surface.rulerDrag is not null || surface.pressedPointer is not null) return;
            if (e.Pointer.Type == PointerType.Mouse) surface.Focus();
            surface.rulerDrag = e.Pointer;
            surface.SetRulerHover(null);
            e.Pointer.Capture(this);
            DragTo(point.Position.X);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            var point = e.GetPosition(this);
            if (e.Pointer == surface.rulerDrag)
            {
                DragTo(point.X);
                e.Handled = true;
            }
            else if (e.Pointer.Type == PointerType.Mouse) UpdateGuide(point);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (e.Pointer != surface.rulerDrag) return;
            var point = e.GetPosition(this);
            surface.StopEdgePan();
            surface.rulerDrag = null;
            e.Pointer.Capture(null);
            surface.Scrub(surface.ViewStart + Math.Clamp(point.X, 0, Bounds.Width), finished: true);
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            if (e.Pointer != surface.rulerDrag) return;
            surface.StopEdgePan();
            surface.rulerDrag = null;
            surface.SetRulerHover(null);
            surface.Scrubbed?.Invoke(surface.scrubPosition, true);
        }

        protected override void OnPointerExited(PointerEventArgs e) => surface.SetRulerHover(null);

        private void UpdateGuide(Point point) =>
            surface.SetRulerHover(new Rect(Bounds.Size).Contains(point) && surface.Document.DurationMs > 0
                ? surface.TimeAt(surface.ViewStart + point.X)
                : null);
    }
}
