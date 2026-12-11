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
    private static readonly long[] RulerSteps = [250, 500, 1000, 2000, 5000, 10000, 30000, 60000, 300000, 900000, 3600000, 86400000];

    private Point pressed;
    private IPointer? rulerDrag;
    public TimelineDocument Document { get; set; } = new();
    public IReadOnlyList<TimelineTrack> Rows { get; set; } = [];
    public IReadOnlyDictionary<string, MediaPreview> Previews { get; init; } = new Dictionary<string, MediaPreview>();
    public long Position { get; set; }
    public Guid? Selection { get; set; }
    public double PixelsPerMs { get; set; } = .08;
    public double ViewStart { get; set; }
    public double ViewWidth { get; set; }
    public event Action<long, TimelineClip?, TimelineTrack?>? Picked;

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
        }

        var playhead = Position * PixelsPerMs;
        if (playhead >= left && playhead <= right)
        {
            context.DrawLine(Playhead, new Point(playhead, 0), new Point(playhead, Bounds.Height));
            context.FillRectangle(EditorTheme.Accent, new Rect(Math.Max(0, playhead - 4), 0, 8, 4), 1);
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
        if (!point.Properties.IsLeftButtonPressed) return;
        pressed = point.Position;
        // The scrollbar and the clip lanes remain available for horizontal swipes.
        if (pressed.Y >= RulerHeight) return;
        rulerDrag = e.Pointer;
        e.Pointer.Capture(this);
        Pick(pressed);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != rulerDrag) return;
        Pick(new Point(e.GetPosition(this).X, 0));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (e.Pointer == rulerDrag)
        {
            Pick(new Point(point.X, 0));
            e.Pointer.Capture(null);
            rulerDrag = null;
            e.Handled = true;
        }
        else if (Math.Abs(point.X - pressed.X) < 10 && Math.Abs(point.Y - pressed.Y) < 10)
        {
            Pick(point);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => rulerDrag = null;

    private void Pick(Point point)
    {
        var time = (long)Math.Clamp(point.X / PixelsPerMs, 0, Document.DurationMs);
        var row = point.Y < RulerHeight ? -1 : (int)(point.Y - RulerHeight) / TrackHeight;
        var track = row >= 0 && row < Rows.Count ? Rows[row] : null;
        Picked?.Invoke(time, track is null ? null : Document.At(track.Id, time), track);
    }
}
