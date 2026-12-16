using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void TouchTimeline()
    {
        var open = ProjectConnection.OpenLocalAsync("touch-timeline", Path.Combine(Harness.Directory, "touch-timeline"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var seed = workspace.EditAsync(doc =>
        {
            var asset = new MediaAsset("demo.mp4", "Demo", MediaKind.Video, 2000, true);
            var main = doc.Tracks.First(t => t.Kind == MediaKind.Video).Id;
            var top = doc.AddTrack(MediaKind.Video).Id;
            var clip = doc.Insert(asset, main, 0);
            doc.Insert(asset, main, 2000);
            doc.Insert(asset, top, 3000);
            doc.Insert(asset, main, 10000);
            return (main, top, clip);
        }).AsTask();
        Harness.Wait(seed);
        var (main, top, clip) = seed.Result;
        var editor = new TimelineEditor(new FakeBackend(), true);
        var window = Harness.Show(editor.Tracks, 410, 320);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout();
            Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var scroll = surface.GetVisualAncestors().OfType<ScrollViewer>().First();
            TimelineClip Current() => workspace.Snapshot().FindClip(clip.Id)!;
            Point At(Guid track, long ms)
            {
                var row = surface.Rows.ToList().FindIndex(t => t.Id == track);
                return surface.TranslatePoint(new Point(ms * surface.PixelsPerMs,
                    TimelineSurface.RulerHeight + (row + .5) * TimelineSurface.TrackHeight), window)!.Value;
            }
            void Touch(Point start, Point end)
            {
                var before = Current();
                using var touch = window.TouchBegin(start, RawInputModifiers.None);
                window.TouchMove(touch, start + (end - start) * .75, RawInputModifiers.None);
                Harness.Pump();
                Harness.Check(Current() == before, "A preview cannot alter the project.");
                window.TouchEnd(touch, end, RawInputModifiers.None);
                Harness.Pump();
            }
            Touch(At(main, 1000), At(main, 1000));
            Harness.Check(surface.Selection == clip.Id, "One tap should select the clip.");
            Touch(At(main, 1000), At(top, 1500));
            Harness.Check(Current().StartMs == 500 && Current().TrackId == top && scroll.Offset.X == 0,
                $"Dragging a selected clip must change track without panning. {Current().StartMs} {scroll.Offset.X}");
            Touch(At(top, 2300), At(top, 1800));
            Harness.Check(Current().EndMs == 2000 && Current().StartMs == 500, "Drag the right grip from 16 dp inside.");
            Touch(At(top, 700), At(top, 950));
            Harness.Check(Current().StartMs == 750 && Current().InMs == 250 && Current().EndMs == 2000,
                "The left grip changes the in point but preserves the end.");
            Touch(At(top, 950), At(top, 700));
            Harness.Check(Current().StartMs == 500 && Current().InMs == 0, "Restoring the source must be possible.");
            // End at 2.89 s (8.8 dp away). Touch snapping has more tolerance than the mouse.
            using (var touch = window.TouchBegin(At(top, 1000), RawInputModifiers.None))
            {
                window.TouchMove(touch, At(top, 1890), RawInputModifiers.None);
                Harness.Check(surface.SnapGuide == 3000 && Current().EndMs == 2000, "Show the snapped end while the model is unchanged.");
                window.TouchEnd(touch, At(top, 1890), RawInputModifiers.None);
                Harness.Pump();
            }
            Harness.Check(surface.SnapGuide is null && Current().EndMs == 3000, "A snapped drop lands exactly at the join and clears the guide.");
            editor.SnapEnabled = false;
            Touch(At(top, 2000), At(top, 1890));
            Harness.Check(Current().EndMs == 2890, "With magnet off, keep the exact touch offset.");
            Touch(At(top, 1890), At(top, 1000));
            editor.SnapEnabled = true;
            var start = At(top, 1000);
            var edge = At(top, 0) + new Vector(surface.ViewWidth - 8, 0);
            using (var touch = window.TouchBegin(start, RawInputModifiers.None))
            {
                window.TouchMove(touch, edge, RawInputModifiers.None);
                Harness.RunFor(340);
                Harness.Check(scroll.Offset.X > 15 && Current().StartMs == 500, "Hold near the edge to pan the preview before drop.");
                window.TouchEnd(touch, edge, RawInputModifiers.None);
                Harness.Pump();
            }
            var stopped = scroll.Offset.X;
            Harness.RunFor(130);
            Harness.Check(scroll.Offset.X == stopped && Current().StartMs > surface.ViewWidth / surface.PixelsPerMs - 540,
                "Drop accounts for edge scrolling, then stops the pan.");
            scroll.Offset = default;
            window.UpdateLayout();
            Harness.Pump();
            var moved = Current();
            Touch(At(main, 3200), At(main, 1900));
            Harness.Check(Current() == moved && scroll.Offset.X > 0, "A swipe on another clip must still pan.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }
}
