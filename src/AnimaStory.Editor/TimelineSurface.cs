using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AnimaStory;

internal sealed class TimelineSurface : Control
{
    internal const int RulerHeight = 30;
    internal const int TrackHeight = 53;
    private static readonly IBrush Video = Brush.Parse("#2E424D");
    private static readonly IBrush Audio = Brush.Parse("#2B413B");
    private static readonly IBrush ClipLabelBackground = Brush.Parse("#D9161616");
    private static readonly Pen GridLine = new(EditorTheme.Surface);
    private static readonly Pen Wave = new(Brush.Parse("#A9D7BB"));
    private static readonly Pen Playhead = new(EditorTheme.Accent, 2);
    private static readonly Pen Selected = new(EditorTheme.Accent, 2);
    private static readonly Pen Hovered = new(Brush.Parse("#AEBECB"));
    private static readonly Pen RulerGuide = new(Brush.Parse("#84BFCBD6"));
    private static readonly Cursor ScrubCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor SelectCursor = new(StandardCursorType.Hand);
    private static readonly long[] RulerSteps = [250, 500, 1000, 2000, 5000, 10000, 30000, 60000, 300000, 900000, 3600000, 86400000];

    private Point pressed;
    private IPointer? pressedPointer;
    private IPointer? rulerDrag;
    private long scrubPosition;
    private Guid? hoveredClip;
    private long? hoveredTime;
    public TimelineDocument Document { get; set; } = new();
    public IReadOnlyList<TimelineTrack> Rows { get; set; } = [];
    public IReadOnlyDictionary<string, MediaPreview> Previews { get; init; } = new Dictionary<string, MediaPreview>();
    public long Position { get; set; }
    public Guid? Selection { get; set; }
    public double PixelsPerMs { get; set; } = .08;
    public double ViewStart { get; set; }
    public double ViewWidth { get; set; }
    public event Action<long, TimelineClip?, TimelineTrack?>? Picked;
    public event Action<long, bool>? Scrubbed;

    public override void Render(DrawingContext context)
    {
        var left = Math.Max(0, ViewStart);
        var right = Math.Min(Bounds.Width, left + (ViewWidth > 0 ? ViewWidth : Bounds.Width));
        if (right <= left) return;
        context.FillRectangle(EditorTheme.Lane, new Rect(left, 0, right - left, Bounds.Height));
        for (var row = 0; row <= Rows.Count; row++)
        {
            var y = RulerHeight + row * TrackHeight;
            context.DrawLine(GridLine, new Point(left, y), new Point(right, y));
        }

        var step = RulerSteps.FirstOrDefault(value => value * PixelsPerMs >= 55, RulerSteps[^1]);
        for (var time = (long)(left / PixelsPerMs / step) * step; time * PixelsPerMs < right; time += step)
        {
            var x = time * PixelsPerMs;
            context.DrawLine(GridLine, new Point(x, 21), new Point(x, RulerHeight));
            DrawText(context, FormatTime(time, step < 1000), x + 5, 3, EditorTheme.Muted);
        }

        foreach (var clip in Document.Clips)
        {
            var x = clip.StartMs * PixelsPerMs;
            var width = Math.Max(1, clip.LengthMs * PixelsPerMs - 1);
            if (x + width < left || x > right) continue;
            var video = clip.Asset.Kind == MediaKind.Video;
            var track = Document.TrackFor(clip);
            var row = 0;
            while (row < Rows.Count && Rows[row].Id != track) row++;
            if (row == Rows.Count) continue;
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
                            context.DrawLine(Wave, new Point(x + pixel, center - bar), new Point(x + pixel, center + bar));
                        }
                    }
                }

                if (x + width - Math.Max(left, x) > 24)
                {
                    var labelX = Math.Max(left, x) + 5;
                    var labelWidth = Math.Min(x + width, right) - labelX - 2;
                    if (labelWidth > 0)
                    {
                        using var labelClip = context.PushClip(new Rect(labelX, top + 2, labelWidth, 17));
                        var text = CreateText(clip.Asset.Name, Brushes.White);
                        context.FillRectangle(ClipLabelBackground, new Rect(labelX, top + 2, Math.Min(labelWidth, text.Width + 6), 17), 3);
                        context.DrawText(text, new Point(labelX + 3, top + 3));
                    }
                }
            }
            if (clip.Id == Selection) context.DrawRectangle(null, Selected, rect.Deflate(1), 6, 6);
            else if (clip.Id == hoveredClip) context.DrawRectangle(null, Hovered, rect.Deflate(0.5), 6, 6);
        }

        if (hoveredTime is long guideTime && rulerDrag is null)
        {
            var x = guideTime * PixelsPerMs;
            if (x >= left && x <= right) context.DrawLine(RulerGuide, new Point(x, 0), new Point(x, Bounds.Height));
        }
        var playhead = Position * PixelsPerMs;
        if (playhead >= left && playhead <= right)
        {
            context.DrawLine(Playhead, new Point(playhead, 0), new Point(playhead, Bounds.Height));
            context.FillRectangle(EditorTheme.Accent,
                new Rect(Math.Max(0, playhead - 4), 0, 8, rulerDrag is null ? 5 : 8), 2);
        }
    }

    private static FormattedText CreateText(string text, IBrush color) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, color);

    private static void DrawText(DrawingContext context, string text, double x, double y, IBrush color) =>
        context.DrawText(CreateText(text, color), new Point(x, y));

    public static string FormatTime(long ms, bool fractions = true)
    {
        var time = TimeSpan.FromMilliseconds(ms);
        var minutes = (int)time.TotalMinutes;
        return fractions ? $"{minutes:00}:{time.Seconds:00}.{time.Milliseconds / 100}" : $"{minutes:00}:{time.Seconds:00}";
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || pressedPointer is not null) return;
        pressed = point.Position;
        pressedPointer = e.Pointer;
        // The scrollbar and the clip lanes remain available for horizontal swipes.
        if (pressed.Y >= RulerHeight) return;
        rulerDrag = e.Pointer;
        e.Pointer.Capture(this);
        Scrub(pressed.X, finished: false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (e.Pointer == rulerDrag)
        {
            Scrub(point.X, finished: false);
            e.Handled = true;
        }
        else if (e.Pointer.Type == PointerType.Mouse) UpdateHover(point);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (e.Pointer == rulerDrag)
        {
            rulerDrag = null;
            pressedPointer = null;
            e.Pointer.Capture(null);
            Scrub(point.X, finished: true);
            e.Handled = true;
        }
        else if (e.Pointer == pressedPointer)
        {
            pressedPointer = null;
            if (Math.Abs(point.X - pressed.X) < 10 && Math.Abs(point.Y - pressed.Y) < 10) Pick(point);
        }
        if (e.Pointer.Type == PointerType.Mouse) UpdateHover(point);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == pressedPointer) pressedPointer = null;
        if (e.Pointer != rulerDrag) return;
        rulerDrag = null;
        UpdateHover(new Point(-1, -1));
        Scrubbed?.Invoke(scrubPosition, true);
    }

    protected override void OnPointerExited(PointerEventArgs e) => UpdateHover(new Point(-1, -1));

    private long TimeAt(double x) => (long)Math.Clamp(x / PixelsPerMs, 0, Document.DurationMs);

    private TimelineTrack? TrackAt(double y)
    {
        var row = y < RulerHeight ? -1 : (int)(y - RulerHeight) / TrackHeight;
        return row >= 0 && row < Rows.Count ? Rows[row] : null;
    }

    private void Scrub(double x, bool finished)
    {
        scrubPosition = TimeAt(x);
        Scrubbed?.Invoke(scrubPosition, finished);
    }

    private void UpdateHover(Point point)
    {
        var inside = point.X >= 0 && point.X < Bounds.Width && point.Y >= 0 && point.Y < Bounds.Height;
        var time = TimeAt(point.X);
        long? guide = inside && point.Y < RulerHeight && Document.DurationMs > 0 ? time : null;
        var clip = inside && TrackAt(point.Y) is { } track ? Document.At(track.Id, time)?.Id : null;
        var cursor = guide.HasValue ? ScrubCursor : clip.HasValue ? SelectCursor : null;
        if (Cursor != cursor) Cursor = cursor;
        if (guide == hoveredTime && clip == hoveredClip) return;
        hoveredTime = guide;
        hoveredClip = clip;
        InvalidateVisual();
    }

    private void Pick(Point point)
    {
        var time = TimeAt(point.X);
        var track = TrackAt(point.Y);
        Picked?.Invoke(time, track is null ? null : Document.At(track.Id, time), track);
    }
}
