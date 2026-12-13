using System.Diagnostics;
using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Automation;

internal static partial class Scenarios
{
    public static void TimelineWorkspace()
    {
        const int seed = 93751;
        var path = Path.Combine(Harness.Directory, "timeline-workspace");
        var open = ProjectConnection.OpenLocalAsync("interaction-timeline", path);
        Harness.Wait(open);
        var connection = open.Result;
        TimelineEditor? editor = null;
        Window? window = null;
        try
        {
            var workspace = connection.Timeline!;
            var create = workspace.EditAsync(doc =>
            {
                var video = new MediaAsset("video.mp4", "Video", MediaKind.Video, 1000, true);
                var audio = new MediaAsset("audio.wav", "Audio", MediaKind.Audio, 1000, true);
                var v2 = doc.AddTrack(MediaKind.Video);
                var a2 = doc.AddTrack(MediaKind.Audio);
                for (var n = 0; n < 36; n++)
                {
                    doc.Append(video);
                    doc.Append(video, v2.Id);
                    doc.Append(audio);
                    doc.Append(audio, a2.Id);
                }
                return true;
            }).AsTask();
            Harness.Wait(create);
            editor = new TimelineEditor(new FakeBackend(), false);
            var grid = new Grid { RowDefinitions = new RowDefinitions("*,*") };
            grid.Children.Add(editor.Preview);
            Grid.SetRow(editor.Tracks, 1);
            grid.Children.Add(editor.Tracks);
            window = Harness.Show(grid, 1100, 800);
            editor.SetWorkspace(workspace);
            window.UpdateLayout();
            Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            Harness.Check(surface.Rows.Count == 4 && surface.Document.Clips.Count == 144, "Expected 144 clips on four lanes.");
            var random = new Random(seed);
            var watch = Stopwatch.StartNew();
            var clicks = 0;
            for (var n = 0; n < 1100; n++)
            {
                if (n % 100 == 99)
                {
                    Harness.Check(editor.RunShortcut(n % 200 == 99 ? AppCommand.TimelineZoomIn : AppCommand.TimelineZoomOut, false), $"Zoom failed at seed {seed}, step {n}.");
                    window.UpdateLayout();
                    Harness.Pump();
                }
                var row = random.Next(surface.Rows.Count);
                var localX = surface.ViewStart + 20 + random.NextDouble() * Math.Max(1, surface.ViewWidth - 50);
                var y = TimelineSurface.RulerHeight + row * TimelineSurface.TrackHeight + 20;
                var target = surface.TranslatePoint(new Point(localX, y), window);
                if (target is null || target.Value.Y >= window.Bounds.Height - 10) continue;
                var time = (long)Math.Clamp(localX / surface.PixelsPerMs, 0, surface.Document.DurationMs);
                var clip = surface.Document.At(surface.Rows[row].Id, time);
                var previous = surface.Selection;
                Click(window, target.Value);
                var expected = clip?.Id == previous ? null : clip?.Id;
                Harness.Check(surface.Selection == expected && editor.Position == time,
                    $"Selection or playhead mismatch at seed {seed}, step {n}.");
                clicks++;
                if (n % 200 == 0)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Harness.Check(frame is not null, $"Missing rendered frame at seed {seed}, step {n}.");
                }
            }
            Harness.Check(clicks > 700, $"Too few visible routed clicks for seed {seed}: {clicks}.");
            var play = editor.Preview.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Play");
            var playPoint = play.TranslatePoint(new Point(play.Bounds.Width / 2, play.Bounds.Height / 2), window)!.Value;
            Click(window, playPoint);
            Harness.Check(editor.IsPlaying, "The play button must start playback.");
            Click(window, playPoint);
            Harness.Check(!editor.IsPlaying, "The play button must pause playback.");
            var chosen = surface.Document.Clips.First();
            var rowIndex = surface.Rows.ToList().FindIndex(r => r.Id == surface.Document.TrackFor(chosen));
            editor.Seek(chosen.StartMs);
            window.UpdateLayout(); Harness.Pump();
            var clickPoint = surface.TranslatePoint(new Point(chosen.StartMs * surface.PixelsPerMs + 8,
                TimelineSurface.RulerHeight + rowIndex * TimelineSurface.TrackHeight + 20), window)!.Value;
            if (surface.Selection == chosen.Id) Click(window, clickPoint);
            Click(window, clickPoint);
            Harness.Check(surface.Selection == chosen.Id, "Fixture clip must be selected before removal.");
            Harness.Check(editor.RunShortcut(AppCommand.RemoveClip, false), "Delete must accept a selected clip.");
            WaitUntil(() => workspace.Snapshot().FindClip(chosen.Id) is null && surface.Selection is null);
            Harness.Check(!editor.RunShortcut(AppCommand.RemoveClip, false), "A second delete must not reuse a removed selection.");
            Harness.Check(workspace.Snapshot().Clips.Count == 143, "Repeated delete must preserve unrelated clips.");

            chosen = surface.Document.Clips.First();
            rowIndex = surface.Rows.ToList().FindIndex(r => r.Id == surface.Document.TrackFor(chosen));
            editor.Seek(chosen.StartMs);
            window.UpdateLayout(); Harness.Pump();
            clickPoint = surface.TranslatePoint(new Point(chosen.StartMs * surface.PixelsPerMs + 8,
                TimelineSurface.RulerHeight + rowIndex * TimelineSurface.TrackHeight + 20), window)!.Value;
            Click(window, clickPoint);
            Harness.Check(surface.Selection == chosen.Id, "Fixture clip must be selected before remote removal.");
            var removal = workspace.EditAsync(doc => doc.Remove(chosen.Id)).AsTask();
            Harness.Wait(removal);
            Harness.Pump();
            Harness.Check(surface.Selection is null, "Remote removal must clear the deleted selection.");
            Harness.Check(!editor.RunShortcut(AppCommand.RemoveClip, false), "Delete must not target an already removed clip.");
            Harness.Check(workspace.Snapshot().Clips.Count == 142, "Remote removal must preserve other clips.");
            Console.WriteLine($"TimelineWorkspace: seed {seed}, {clicks} routed selections, 11 zoom changes, 144 clips, {watch.Elapsed.TotalMilliseconds:F0} ms.");
        }
        finally
        {
            editor?.Dispose();
            window?.Close();
            Harness.Wait(connection.DisposeAsync().AsTask());
        }
    }

    public static void Timeline()
    {
        var document = new TimelineDocument();
        var asset = new MediaAsset("test.mp4", "Fixture", MediaKind.Video, 2000, true);
        var track = document.Tracks[0];
        var first = document.Append(asset);
        var second = document.Append(asset);
        var surface = new TimelineSurface { Document = document, Rows = [track], PixelsPerMs = .1, Width = 600, Height = 100, Focusable = true };
        var grid = new Grid { Width = 600, Height = 100, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        grid.Children.Add(surface);
        grid.Children.Add(surface.CreateRulerInput());
        var window = Harness.Show(grid, 600, 150);
        try
        {
            using var frame = window.CaptureRenderedFrame();
            Harness.Check(frame is not null, "The timeline must render a frame.");
            long pickedTime = -1;
            TimelineClip? pickedClip = null;
            var picks = 0;
            surface.Picked += (time, clip, _) => { pickedTime = time; pickedClip = clip; picks++; };
            long scrubTime = -1;
            var finished = false;
            surface.Scrubbed += (time, done) => { scrubTime = time; finished = done; };
            TimelineClip? context = null;
            surface.ClipContextRequested += (_, clip, _) => context = clip;
            Click(window, new Point(50, 50));
            Harness.Check(picks == 1 && pickedClip?.Id == first.Id && pickedTime == 500, "Click must select the first clip at 500 ms.");
            Click(window, new Point(250, 50), MouseButton.Right);
            Harness.Check(context?.Id == second.Id && picks == 1, "Right-click must request context for the second clip without a left click.");
            window.MouseMove(new Point(20, 10), RawInputModifiers.None);
            window.MouseDown(new Point(20, 10), MouseButton.Left, RawInputModifiers.None);
            Harness.Check(surface.IsFocused, "Mouse ruler interaction must focus the timeline.");
            window.MouseMove(new Point(350, 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(new Point(700, 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(new Point(150, 10), RawInputModifiers.LeftMouseButton);
            window.MouseUp(new Point(150, 10), MouseButton.Left, RawInputModifiers.None);
            Harness.Check(finished && scrubTime == 1500, "Captured ruler drag must continue outside and finish after reentry.");
            var watch = Stopwatch.StartNew();
            for (var n = 0; n < 1200; n++)
            {
                var x = n % 2 == 0 ? 50 : 250;
                Click(window, new Point(x, 50));
                Harness.Check(pickedClip?.Id == (n % 2 == 0 ? first.Id : second.Id), "Selection diverged under repeated clicks.");
                if (n % 20 == 0) window.MouseMove(new Point(10 + n % 390, 10), RawInputModifiers.None);
            }
            Harness.Check(picks == 1201, "Each left click must produce exactly one selection event.");
            Console.WriteLine($"Timeline: 1200 selection clicks, 60 ruler movements, {watch.Elapsed.TotalMilliseconds:F0} ms.");
        }
        finally { window.Close(); Harness.Pump(); }
    }

    private static void Click(Window window, Point point, MouseButton button = MouseButton.Left)
    {
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, button, RawInputModifiers.None);
        window.MouseUp(point, button, RawInputModifiers.None);
        Harness.Pump();
    }

    private static void WaitUntil(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("Timed out waiting for the timeline to update.");
            Harness.Pump();
            Thread.Sleep(2);
        }
    }
}
