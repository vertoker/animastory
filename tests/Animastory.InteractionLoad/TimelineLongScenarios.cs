using System.Diagnostics;
using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;

internal static partial class Scenarios
{
    public static void TimelineFollowAndEdgePan()
    {
        var open = ProjectConnection.OpenLocalAsync("follow", Path.Combine(Harness.Directory, "follow"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        Harness.Wait(workspace.EditAsync(doc => doc.Append(new MediaAsset("long.mp4", "Long", MediaKind.Video, 196000, false))).AsTask());
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 890, 400);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var ruler = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface.RulerInput>().Single();
            var scroll = surface.GetVisualAncestors().OfType<ScrollViewer>().First();
            var left = ruler.TranslatePoint(new Point(1, 10), window)!.Value;
            var right = ruler.TranslatePoint(new Point(ruler.Bounds.Width - 2, 10), window)!.Value;
            window.MouseMove(left, RawInputModifiers.None);
            Harness.Check(surface.HasRulerGuide, "Hovering must show the guide.");
            window.MouseDown(left, MouseButton.Left, RawInputModifiers.None);
            Harness.Check(!surface.HasRulerGuide, "Pressing must immediately hide the guide.");
            window.MouseMove(right, RawInputModifiers.LeftMouseButton);
            var start = editor.Position;
            Harness.RunFor(400);
            Harness.Check(scroll.Offset.X > 25 && editor.Position > start + 300, "Holding at the right edge must keep panning and seeking.");
            var panned = scroll.Offset.X;
            window.MouseMove(left, RawInputModifiers.LeftMouseButton);
            Harness.RunFor(200);
            Harness.Check(scroll.Offset.X < panned - 10, "Holding at the left edge must rewind.");
            window.MouseUp(left, MouseButton.Left, RawInputModifiers.None);
            var stopped = scroll.Offset.X;
            Harness.RunFor(100);
            Harness.Check(scroll.Offset.X == stopped, "Pan must stop on pointer release.");

            editor.Seek(2000);
            editor.SetPlayback(true);
            void PanAway() => scroll.Offset = new Vector(4000, 0);
            PanAway();
            Harness.RunFor(300);
            Harness.Check(scroll.Offset.X == 4000, "Manual browsing during play must be respected.");
            editor.SetPlayback(false);
            Harness.Check(scroll.Offset.X == 4000, "Pause must not jump to the playhead.");
            editor.SetPlayback(true);
            Harness.Check(scroll.Offset.X < 400, "Play must reveal the playhead immediately.");
            PanAway();
            Harness.RunFor(TimelineEditor.ManualScrollDelay + 250);
            Harness.Check(scroll.Offset.X < 700, "Idle follow must resume after browsing.");
            editor.AutoFollow = false;
            PanAway();
            Harness.RunFor(TimelineEditor.ManualScrollDelay + 250);
            Harness.Check(scroll.Offset.X == 4000, "Disabled follow must not move the view.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void TimelineZoomCap()
    {
        var first = ProjectConnection.OpenLocalAsync("timeline-cap", Path.Combine(Harness.Directory, "timeline-cap"));
        var second = ProjectConnection.OpenLocalAsync("timeline-short", Path.Combine(Harness.Directory, "timeline-short"));
        Harness.Wait(first); Harness.Wait(second);
        var longProject = first.Result;
        var shortProject = second.Result;
        var longClip = longProject.Timeline!.EditAsync(doc => doc.Append(new MediaAsset("long.mp4", "Long", MediaKind.Video, 10000000, false))).AsTask();
        var shortClip = shortProject.Timeline!.EditAsync(doc => doc.Append(new MediaAsset("short.mp4", "Short", MediaKind.Video, 3000, false))).AsTask();
        Harness.Wait(longClip); Harness.Wait(shortClip);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 1100, 420);
        try
        {
            editor.SetWorkspace(longProject.Timeline);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var capped = surface.PixelsPerMs;
            Harness.Check(Math.Abs(capped - .04) < .000001, "Long project must start at the canvas-width cap.");
            editor.RunShortcut(AppCommand.TimelineZoomOut, false);
            window.UpdateLayout(); Harness.Pump();
            Harness.Check(Math.Abs(surface.PixelsPerMs - .02) < .000001, "The first zoom-out must reduce scale even when canvas width is capped.");
            editor.SetWorkspace(shortProject.Timeline);
            window.UpdateLayout(); Harness.Pump();
            Harness.Check(Math.Abs(surface.PixelsPerMs - .08) < .000001, "A short project must start with the normal zoom after an extreme project.");
            editor.RunShortcut(AppCommand.TimelineZoomIn, false);
            var edit = shortProject.Timeline.EditAsync(doc => doc.Append(new MediaAsset("short2.mp4", "Short 2", MediaKind.Video, 3000, false))).AsTask();
            Harness.Wait(edit);
            Harness.Check(Math.Abs(surface.PixelsPerMs - .16) < .000001, "A normal project edit must retain its chosen zoom.");
        }
        finally
        {
            editor.Dispose(); window.Close();
            Harness.Wait(longProject.DisposeAsync().AsTask());
            Harness.Wait(shortProject.DisposeAsync().AsTask());
        }
    }

    public static void TimelineLongNavigation()
    {
        const int seed = 746321;
        var path = Path.Combine(Harness.Directory, "timeline-long");
        var open = ProjectConnection.OpenLocalAsync("timeline-long", path);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var setup = workspace.EditAsync(doc =>
        {
            var video = new MediaAsset("long.mp4", "Fixture", MediaKind.Video, 1000, true);
            var tracks = new List<TimelineTrack> { doc.Tracks[0] };
            for (var n = 1; n < 12; n++) tracks.Add(doc.AddTrack(MediaKind.Video));
            foreach (var track in tracks)
                for (var n = 0; n < 100; n++) doc.Insert(video, track.Id, n * 2500L);
            return true;
        }).AsTask();
        Harness.Wait(setup);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 1100, 420);
        Guid movedId = default;
        long originalStart = 0;
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var viewers = surface.GetVisualAncestors().OfType<ScrollViewer>().ToArray();
            var horizontal = viewers[0];
            var vertical = viewers[1];
            var viewport = surface.TranslatePoint(new Point(surface.ViewStart + 80, surface.RulerTop + 50), window)!.Value;
            for (var n = 0; n < 100; n++) window.MouseWheel(viewport, new Vector(-1, 0), RawInputModifiers.None);
            Harness.Pump(); window.UpdateLayout();
            Harness.Check(horizontal.Offset.X > 500, "Mouse wheel must move the timeline far from the playhead.");
            var before = (horizontal.Offset.X + horizontal.Viewport.Width / 2) / surface.PixelsPerMs;
            Harness.Check(editor.Position == 0, "Navigation must not move the playhead.");
            Harness.Check(editor.RunShortcut(AppCommand.TimelineZoomIn, false), "Zoom in must be available.");
            window.UpdateLayout(); Harness.Pump(); window.UpdateLayout(); Harness.Pump();
            var after = (horizontal.Offset.X + horizontal.Viewport.Width / 2) / surface.PixelsPerMs;
            Harness.Check(Math.Abs(after - before) < 30, $"Zoom must retain the visible time away from the playhead: {before:F1} -> {after:F1} ms.");
            for (var n = 0; n < 100; n++)
            {
                editor.RunShortcut(AppCommand.TimelineZoomOut, false);
                editor.RunShortcut(AppCommand.TimelineZoomIn, false);
            }
            window.UpdateLayout(); Harness.Pump();
            var repeated = (horizontal.Offset.X + horizontal.Viewport.Width / 2) / surface.PixelsPerMs;
            Harness.Check(Math.Abs(repeated - before) < 30, $"Rapid zoom pairs must not drift: {before:F1} -> {repeated:F1} ms.");
            var anchor = (horizontal.Offset.X + 80) / surface.PixelsPerMs;
            window.MouseWheel(viewport, new Vector(0, 1), RawInputModifiers.None);
            Harness.Pump(); window.UpdateLayout();
            Harness.Check(Math.Abs((horizontal.Offset.X + 80) / surface.PixelsPerMs - anchor) < 15 &&
                surface.PixelsPerMs > .16, "Wheel zoom must keep the time under the pointer fixed.");
            window.MouseWheel(viewport, new Vector(0, -1), RawInputModifiers.None);
            for (var n = 0; n < 35; n++) window.MouseWheel(viewport, new Vector(0, -1), RawInputModifiers.Alt);
            Harness.Pump(); window.UpdateLayout();
            Harness.Check(vertical.Offset.Y > 0, "Alt+wheel must scroll the multitrack viewport.");
            var random = new Random(seed);
            var watch = Stopwatch.StartNew();
            for (var n = 0; n < 1000; n++)
            {
                var x = surface.ViewStart + surface.ViewWidth * (.25 + random.NextDouble() * .5);
                var y = surface.RulerTop + TimelineSurface.RulerHeight + 20;
                var point = surface.TranslatePoint(new Point(x, y), window)!.Value;
                var row = Math.Clamp((int)(y - TimelineSurface.RulerHeight) / TimelineSurface.TrackHeight, 0, surface.Rows.Count - 1);
                var time = (long)Math.Clamp(x / surface.PixelsPerMs, 0, surface.Document.DurationMs);
                var candidate = surface.Document.At(surface.Rows[row].Id, time);
                var previous = surface.Selection;
                Click(window, point);
                Harness.Check(surface.Selection == (candidate?.Id == previous ? null : candidate?.Id) && editor.Position == time,
                    $"Selection at far zoomed/vertical viewport diverged, seed {seed}, step {n}.");
                if (n % 100 == 0)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Harness.Check(frame is not null, "The long timeline must render after navigation.");
                }
            }
            Harness.Check(workspace.Snapshot().Clips.Count == 1200, "Navigation must not lose clips.");
            var visibleRow = Math.Clamp((int)(surface.RulerTop + 20) / TimelineSurface.TrackHeight, 0, surface.Rows.Count - 1);
            var lane = surface.Rows[visibleRow];
            var visibleStart = (long)Math.Ceiling(surface.ViewStart / surface.PixelsPerMs);
            var visibleEnd = (long)Math.Floor((surface.ViewStart + surface.ViewWidth) / surface.PixelsPerMs);
            var moving = surface.Document.TrackRange(lane.Id, visibleStart, visibleEnd).ToArray()
                .First(clip => clip.StartMs >= visibleStart && clip.StartMs + 2200 < visibleEnd && clip.StartMs < 247000);
            movedId = moving.Id;
            originalStart = moving.StartMs;
            var dragTimes = new List<double>();
            var dispatchTimes = new List<double>();
            for (var n = 0; n < 12; n++)
            {
                var from = originalStart + (n % 2 == 0 ? 0 : 1200);
                var to = originalStart + (n % 2 == 0 ? 1200 : 0);
                var rowY = TimelineSurface.RulerHeight + visibleRow * TimelineSurface.TrackHeight + 20;
                var fromPoint = surface.TranslatePoint(new Point((from + 250) * surface.PixelsPerMs, rowY), window)!.Value;
                var toPoint = surface.TranslatePoint(new Point((to + 250) * surface.PixelsPerMs, rowY), window)!.Value;
                var operation = Stopwatch.StartNew();
                window.MouseMove(fromPoint); window.MouseDown(fromPoint, MouseButton.Left);
                window.MouseMove(toPoint); window.MouseUp(toPoint, MouseButton.Left);
                Dispatcher.UIThread.Post(() => dispatchTimes.Add(operation.Elapsed.TotalMilliseconds), DispatcherPriority.Background);
                WaitUntil(() => workspace.Snapshot().FindClip(moving.Id)?.StartMs == to && surface.Document.FindClip(moving.Id)?.StartMs == to);
                dragTimes.Add(operation.Elapsed.TotalMilliseconds);
            }
            Harness.Pump();
            Harness.Check(dispatchTimes.Count == 12, "Each drag must allow the queued UI work to run.");
            dragTimes.Sort(); dispatchTimes.Sort();
            var selectedY = TimelineSurface.RulerHeight + visibleRow * TimelineSurface.TrackHeight + 20;
            var origin = surface.TranslatePoint(new Point((originalStart + 250) * surface.PixelsPerMs, selectedY), window)!.Value;
            var outside = new Point(window.Bounds.Width + 50, origin.Y);
            window.MouseMove(origin); window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(outside); window.MouseUp(outside, MouseButton.Left); Harness.Pump();
            Harness.Check(workspace.Snapshot().Clips.Count == 1200 && workspace.Snapshot().FindClip(moving.Id)?.StartMs == originalStart,
                "Repeated far drag and a drop beyond the viewport must preserve clip identity, position and project size.");
            Console.WriteLine($"TimelineLongNavigation: seed {seed}, 1200 clips, 137 routed wheel events, 200 zoom changes, 1000 selections in {watch.Elapsed.TotalMilliseconds:F0} ms. " +
                $"12 drags p50 {dragTimes[5]:F1} ms, max {dragTimes[^1]:F1} ms; background dispatch max {dispatchTimes[^1]:F1} ms.");
        }
        finally
        {
            editor.Dispose(); window.Close();
            Harness.Wait(connection.DisposeAsync().AsTask());
        }
        var reopen = ProjectConnection.OpenLocalAsync("timeline-long", path);
        Harness.Wait(reopen);
        try
        {
            var saved = reopen.Result.Timeline!.Snapshot();
            Harness.Check(saved.Clips.Count == 1200 && saved.FindClip(movedId)?.StartMs == originalStart,
                "The 1200-clip project must retain its far clip and all other clips after reopening.");
        }
        finally { Harness.Wait(reopen.Result.DisposeAsync().AsTask()); }
    }
}
