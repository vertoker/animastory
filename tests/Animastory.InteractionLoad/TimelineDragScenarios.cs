using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void TimelineDrag()
    {
        var path = Path.Combine(Harness.Directory, "timeline-drag");
        var open = ProjectConnection.OpenLocalAsync("drag-fixture", path);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var create = workspace.EditAsync(doc =>
        {
            var video = new MediaAsset("v.mp4", "Fixture", MediaKind.Video, 2000, true);
            var top = doc.AddTrack(MediaKind.Video);
            var source = doc.Insert(video, doc.Tracks[0].Id, 0);
            var blocker = doc.Insert(video, doc.Tracks[0].Id, 5000);
            return (source, blocker, top);
        }).AsTask();
        Harness.Wait(create);
        var (clip, blocker, top) = create.Result;
        var sourceTrack = workspace.Snapshot().TrackFor(clip);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 1000, 360);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            IPointer? captured = null;
            surface.PointerPressed += (_, e) => captured = e.Pointer;
            Point At(Guid track, long time)
            {
                var row = surface.Rows.ToList().FindIndex(r => r.Id == track);
                return surface.TranslatePoint(new Point(time * surface.PixelsPerMs, TimelineSurface.RulerHeight + row * TimelineSurface.TrackHeight + 20), window)!.Value;
            }
            void Begin(Point start)
            {
                window.MouseMove(start, RawInputModifiers.None);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            }
            void Move(Point end) => window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            void End(Point end) { window.MouseUp(end, MouseButton.Left, RawInputModifiers.None); Harness.Pump(); }
            Begin(At(sourceTrack, 500));
            Move(At(top.Id, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == clip, "Drag preview must not write the project.");
            if (Environment.GetEnvironmentVariable("ANIMASTORY_INTERACTION_SCREENSHOT") is { Length: > 0 } screenshot)
            {
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing drag preview frame.");
                using var image = File.Create(screenshot);
                frame.Save(image, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
            End(At(top.Id, 3000));
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.TrackId == top.Id);
            var moved = workspace.Snapshot().FindClip(clip.Id)!;
            Harness.Check(moved.StartMs == 2500 && moved.InMs == clip.InMs && moved.LengthMs == clip.LengthMs, "Drag must preserve its pointer anchor and source range.");

            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 5500));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved && workspace.Snapshot().FindClip(blocker.Id) == blocker,
                "Overlapping preview must preserve both clips.");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            End(At(sourceTrack, 5500));
            var audioTrack = workspace.Snapshot().Tracks.Single(track => track.Kind == MediaKind.Audio);
            Begin(At(top.Id, 3000)); Move(At(audioTrack.Id, 3000)); End(At(audioTrack.Id, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved && workspace.Snapshot().FindClip(blocker.Id) == blocker,
                "Dropping video on an audio track must not modify either clip.");
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3000));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            End(At(sourceTrack, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved, "Escape must cancel the drag.");
            Begin(At(top.Id, 3000)); Move(new Point(-30, -30)); End(new Point(-30, -30));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved, "Dropping outside must cancel the drag.");
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3000));
            captured!.Capture(null);
            End(At(sourceTrack, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved, "Lost pointer capture must cancel the drag.");
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3000)); Move(At(top.Id, 3000)); End(At(top.Id, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == moved, "A drag returning to its origin must not change the clip.");

            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3000));
            var remote = workspace.EditAsync(doc => doc.SetAppearance(clip.Id, new ClipAppearance(.5, 0, 0, 1))).AsTask();
            Harness.Wait(remote);
            End(At(sourceTrack, 3000));
            Harness.Pump();
            var changed = workspace.Snapshot().FindClip(clip.Id)!;
            Harness.Check(changed.TrackId == top.Id && changed.StartMs == 2500 && changed.Visual.Scale == .5,
                "Drop must not overwrite a concurrent clip edit.");
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3480)); End(At(sourceTrack, 3480));
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.TrackId == sourceTrack);
            Harness.Check(workspace.Snapshot().FindClip(clip.Id)!.StartMs == 3000, "A nearby valid edge must snap without overlap.");
            var beforeTouch = workspace.Snapshot().FindClip(clip.Id)!;
            using (var touch = window.TouchBegin(At(sourceTrack, 3500), RawInputModifiers.None))
            {
                window.TouchMove(touch, At(top.Id, 3000), RawInputModifiers.None);
                window.TouchEnd(touch, At(top.Id, 3000), RawInputModifiers.None);
            }
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == beforeTouch, "Touch movement must not start a mouse clip drag.");
            editor.RunShortcut(AppCommand.TimelineZoomIn, false);
            editor.RunShortcut(AppCommand.TimelineZoomIn, false);
            window.UpdateLayout(); Harness.Pump();
            var scroll = surface.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(500, 0);
            window.UpdateLayout(); Harness.Pump();
            Harness.Check(scroll.Offset.X > 0, "The zoomed timeline must scroll for the drag test.");
            Begin(At(sourceTrack, 3500)); Move(At(top.Id, 3000)); End(At(top.Id, 3000));
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.TrackId == top.Id);
            Harness.Check(workspace.Snapshot().FindClip(clip.Id)!.StartMs == 2500, "Drag must retain its anchor after zoom and scroll.");
            for (var n = 0; n < 100; n++)
            {
                var from = n % 2 == 0 ? top.Id : sourceTrack;
                var to = n % 2 == 0 ? sourceTrack : top.Id;
                var start = n % 2 == 0 ? 2500L : 3000L;
                var destination = n % 2 == 0 ? 3000L : 2500L;
                var begin = At(from, start + 500);
                var end = At(to, destination + 500);
                Begin(begin);
                for (var step = 1; step <= 4; step++)
                    Move(new Point(begin.X + (end.X - begin.X) * step / 4, begin.Y + (end.Y - begin.Y) * step / 4));
                End(end);
                WaitUntil(() => workspace.Snapshot().FindClip(clip.Id) is { } result && result.TrackId == to && result.StartMs == destination);
                if (n % 10 == 0)
                {
                    var unchanged = workspace.Snapshot().FindClip(clip.Id)!;
                    Begin(At(to, destination + 500)); Move(At(audioTrack.Id, destination + 500));
                    if (n % 20 == 0) window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    End(At(audioTrack.Id, destination + 500));
                    Harness.Check(workspace.Snapshot().FindClip(clip.Id) == unchanged, $"Cancelled or invalid drag changed the clip at iteration {n}.");
                }
            }
            var adjacent = workspace.EditAsync(doc => doc.Insert(clip.Asset, top.Id, 4540)).AsTask();
            Harness.Wait(adjacent);
            var beforeReturn = workspace.Snapshot().FindClip(clip.Id)!;
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3000)); Move(At(top.Id, 3000)); End(At(top.Id, 3000));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == beforeReturn,
                "Returning to the original position must not snap to a nearby clip.");
            Harness.Wait(connection.Shared.FlushAsync());
            var duplicatePath = Path.Combine(Harness.Directory, "timeline-drag-copy");
            foreach (var file in System.IO.Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == "writer.lock") continue;
                var destination = Path.Combine(duplicatePath, Path.GetRelativePath(path, file));
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
            var duplicateOpen = ProjectConnection.OpenLocalAsync("drag-fixture", duplicatePath);
            Harness.Wait(duplicateOpen);
            var duplicate = duplicateOpen.Result;
            Harness.Check(duplicate.Timeline!.Snapshot().FindClip(clip.Id) == beforeReturn,
                "The second workspace must contain the same clip ID and data.");
            Begin(At(top.Id, 3000)); Move(At(sourceTrack, 3500));
            editor.SetWorkspace(duplicate.Timeline);
            End(At(sourceTrack, 3500));
            Harness.Check(workspace.Snapshot().FindClip(clip.Id) == beforeReturn &&
                duplicate.Timeline.Snapshot().FindClip(clip.Id) == beforeReturn,
                "Switching directly between workspaces must cancel the pending drag in both projects.");
            editor.SetWorkspace(null);
            Harness.Wait(duplicate.DisposeAsync().AsTask());
            Console.WriteLine("TimelineDrag: 100 successful cross-track drags, 400 intermediate moves and 10 cancelled or invalid drops.");
        }
        finally
        {
            window.Close();
            editor.Dispose();
            Harness.Wait(connection.DisposeAsync().AsTask());
        }
        var reopen = ProjectConnection.OpenLocalAsync("drag-fixture", path);
        Harness.Wait(reopen);
        try
        {
            var saved = reopen.Result.Timeline!.Snapshot();
            var clipAfter = saved.FindClip(clip.Id)!;
            Harness.Check(clipAfter.TrackId == top.Id && clipAfter.StartMs == 2500 && clipAfter.Visual.Scale == .5 && saved.FindClip(blocker.Id) == blocker,
                "Reopened project must retain the successful move and concurrent edit without changing the blocker.");
        }
        finally { Harness.Wait(reopen.Result.DisposeAsync().AsTask()); }
    }
}
