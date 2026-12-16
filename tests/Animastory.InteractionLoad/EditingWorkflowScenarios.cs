using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void TrackRemovalRequiresConfirmation()
    {
        var open = ProjectConnection.OpenLocalAsync("confirm", Path.Combine(Harness.Directory, "confirm"));
        Harness.Wait(open);
        var source = open.Result.Timeline!;
        Harness.Wait(source.EditAsync(doc =>
        {
            doc.Append(new MediaAsset("test.mp4", "Test", MediaKind.Video, 4000, false, new string('a', 64)));
            return doc.Append(new MediaAsset("test.wav", "Test", MediaKind.Audio, 4000, true, new string('b', 64)));
        }).AsTask());
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 880, 400);
        try
        {
            editor.SetWorkspace(source);
            Harness.Pump(); window.UpdateLayout();
            Grid Request(string name)
            {
                var header = editor.Tracks.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == name)
                    .GetVisualAncestors().OfType<Grid>().First();
                var deletion = header.ContextMenu!.ItemsSource!.Cast<object>().OfType<MenuItem>().Last();
                deletion.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Harness.Pump();
                return header;
            }
            void Answer(string name)
            {
                var header = Request("V1");
                var flyout = (Flyout)FlyoutBase.GetAttachedFlyout(header)!;
                Harness.Check(flyout.IsOpen && source.Snapshot().Clips.Count == 2, "Opening the prompt must preserve both tracks.");
                var content = (StackPanel)flyout.Content!;
                content.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Harness.Pump();
            }
            Answer("Cancel");
            Harness.Check(source.Snapshot().Clips.Count == 2, "Declining must preserve the track.");
            Answer("Delete track");
            WaitUntil(() => source.Snapshot().Clips.Count == 1);
            editor.ConfirmTrackRemoval = false;
            Request("A1");
            WaitUntil(() => source.Snapshot().Tracks.Count == 0);
            Harness.Check(source.Assets().Count == 2, "Removing tracks must keep source assets.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void MediaMarqueeDropAndTrim()
    {
        var open = ProjectConnection.OpenLocalAsync("gestures", Path.Combine(Harness.Directory, "gestures"));
        Harness.Wait(open);
        var source = open.Result.Timeline!;
        var seed = source.EditAsync(doc =>
        {
            var old = doc.Append(new MediaAsset("long.mp4", "Long", MediaKind.Video, 40000, false));
            var top = doc.AddTrack(MediaKind.Video);
            for (var i = 0; i < 3; i++)
                doc.Append(new MediaAsset($"s{i}.mp4", $"0{i}", MediaKind.Video, 1000, false), top.Id);
            for (var i = 0; i < 6; i++) doc.AddTrack(MediaKind.Audio);
            return old;
        }).AsTask();
        Harness.Wait(seed);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { editor.Library, editor.Tracks } };
        Grid.SetRow(editor.Tracks, 1);
        var window = Harness.Show(root, 1000, 800);
        try
        {
            editor.SetWorkspace(source);
            window.UpdateLayout(); Harness.Pump();
            var list = root.GetVisualDescendants().OfType<ListBox>().Single();
            var surface = root.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var viewers = surface.GetVisualAncestors().OfType<ScrollViewer>().ToArray();
            Point Row(int n, int x = 70) => list.ContainerFromIndex(n)!.TranslatePoint(new Point(x, 15), window)!.Value;
            void Press(Point p, RawInputModifiers mods = RawInputModifiers.None)
            {
                window.MouseMove(p, mods);
                window.MouseDown(p, MouseButton.Left, mods);
            }
            void Hold(Point p) { window.MouseMove(p, RawInputModifiers.LeftMouseButton); Harness.Pump(); }
            void End(Point p) { window.MouseUp(p, MouseButton.Left); Harness.Pump(); }
            Point At(int ms) => surface.TranslatePoint(new Point(ms * surface.PixelsPerMs, TimelineSurface.RulerHeight + TimelineSurface.TrackHeight + 20), window)!.Value;
            Press(Row(0)); End(Row(0));
            Press(Row(2), RawInputModifiers.Control); End(Row(2));
            Harness.Check(list.SelectedItems!.Count == 2, "Ctrl-click must add a second item.");
            Press(Row(0), RawInputModifiers.Shift); End(Row(0));
            Harness.Check(list.SelectedItems.Count == 3, "Shift-click must span three items.");
            Press(Row(0, 3)); Hold(Row(1, 200)); End(Row(1, 200));
            Harness.Check(list.SelectedItems.Count == 2, "Rubber band must reach two items.");
            var old = seed.Result;
            Press(Row(1)); Hold(At(3000));
            Harness.Check(surface.DropPreview.Count == 2 && surface.DropPreview[1].StartMs == 4000, "Drag must preview consecutive clips.");
            Harness.Check(source.Snapshot().FindClip(old.Id) == old, "Hovering must not mutate the project.");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            End(At(3000));
            Harness.Check(surface.DropPreview.Count == 0 && source.Snapshot().FindClip(old.Id) == old, "Escape cancels the drop.");
            Press(Row(1)); Hold(At(3000)); End(At(3000));
            WaitUntil(() => source.Snapshot().FindClip(old.Id)?.EndMs == 3000);
            Harness.Check(source.Snapshot().At(old.TrackId, 5000)?.InMs == 5000, "Right fragment must have its correct source offset.");
            Press(At(2975)); Hold(At(2475)); End(At(2475));
            WaitUntil(() => source.Snapshot().FindClip(old.Id)?.EndMs == 2500);
            Press(At(2475)); Hold(At(3475)); End(At(3475));
            WaitUntil(() => source.Snapshot().FindClip(old.Id)?.EndMs == 3000);
            var bars = root.GetVisualDescendants().OfType<ScrollBar>().Where(b => b.Parent is Grid && b.GetVisualAncestors().Contains(editor.Tracks) && b.TemplatedParent is null).ToArray();
            var zoom = surface.PixelsPerMs;
            var outer = viewers[1];
            foreach (var direction in new[] { Orientation.Horizontal, Orientation.Vertical })
            {
                var horizontal = direction == Orientation.Horizontal;
                var point = outer.TranslatePoint(new Point(horizontal ? 320 : outer.Bounds.Width - 5, horizontal ? outer.Bounds.Height - 5 : 100), window)!.Value;
                window.MouseMove(point); Harness.Pump(); window.UpdateLayout();
                Harness.Check(bars.Any(b => b.Orientation == direction && b.IsVisible && b.Classes.Contains("near") && b.IsHitTestVisible), "Missing hover bar " + direction);
                window.MouseWheel(point, new Vector(0, -1), RawInputModifiers.None);
                Harness.Pump();
                Harness.Check(surface.PixelsPerMs == zoom && (horizontal ? viewers[0].Offset.X : outer.Offset.Y) > 0, "Wheel must scroll " + direction);
                window.MouseMove(new Point(120, 55)); Harness.Pump();
                Harness.Check(bars.All(b => b.IsVisible && !b.Classes.Contains("near") && !b.IsHitTestVisible), "Bars should shrink on exit without blocking clips.");
            }
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }
    public static void TimelineDragOverwritesOccupiedTrack()
    {
        var open = ProjectConnection.OpenLocalAsync("overwrite-drag", Path.Combine(Harness.Directory, "overwrite-drag"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var seed = workspace.EditAsync(doc =>
        {
            var longClip = doc.Append(new MediaAsset("long.mp4", "Long", MediaKind.Video, 10000, false));
            var upper = doc.AddTrack(MediaKind.Video);
            var dragged = doc.Insert(new MediaAsset("short.mp4", "Short", MediaKind.Video, 2000, false), upper.Id, 0);
            return (longClip, dragged, upper);
        }).AsTask();
        Harness.Wait(seed);
        var (longClip, dragged, upper) = seed.Result;
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 1000, 360);
        try
        {
            editor.SetWorkspace(workspace); window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            Point At(Guid track, long ms)
            {
                var row = surface.Rows.ToList().FindIndex(r => r.Id == track);
                return surface.TranslatePoint(new Point(ms * surface.PixelsPerMs, TimelineSurface.RulerHeight + row * TimelineSurface.TrackHeight + 20), window)!.Value;
            }
            var start = At(upper.Id, 500);
            var target = At(longClip.TrackId, 4500);
            window.MouseMove(start); window.MouseDown(start, MouseButton.Left);
            window.MouseMove(target, RawInputModifiers.LeftMouseButton); Harness.Pump();
            var valid = typeof(TimelineSurface).GetField("dragValid", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Harness.Check((bool)valid.GetValue(surface)!, "Overlapping drag preview must be valid.");
            Harness.Check(workspace.Snapshot().FindClip(longClip.Id) == longClip, "Preview must not mutate the occupied clip.");
            window.MouseUp(target, MouseButton.Left); Harness.Pump();
            WaitUntil(() => workspace.Snapshot().FindClip(dragged.Id)?.TrackId == longClip.TrackId);
            var snapshot = workspace.Snapshot();
            var moved = snapshot.FindClip(dragged.Id)!;
            var left = snapshot.FindClip(longClip.Id)!;
            var right = snapshot.At(longClip.TrackId, 6500)!;
            Harness.Check(moved.StartMs == 4000 && moved.LengthMs == 2000 && moved.InMs == 0, "Moved clip timing must retain its source offset.");
            Harness.Check(left.StartMs == 0 && left.LengthMs == 4000 && left.InMs == 0, "Left fragment must retain its timing.");
            Harness.Check(right.StartMs == 6000 && right.LengthMs == 4000 && right.InMs == 6000, "Right fragment must retain its source offset.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void AudioOnlyMovieExportOptions()
    {
        var open = ProjectConnection.OpenLocalAsync("audio-export", Path.Combine(Harness.Directory, "audio-export"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        Harness.Wait(workspace.EditAsync(doc => doc.Append(new MediaAsset("audio.wav", "Audio", MediaKind.Audio, 2000, true))).AsTask());
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.ExportPanel, 500, 500);
        try
        {
            editor.SetWorkspace(workspace); window.UpdateLayout(); Harness.Pump();
            var controls = editor.ExportPanel.GetVisualDescendants().OfType<ComboBox>().ToArray();
            var format = controls.Single(c => c.ItemsSource!.Cast<object>().Any(o => o.ToString() == "MP4 · H.264 + AAC"));
            var tracks = controls.Single(c => c != format);
            var button = editor.ExportPanel.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Export file…");
            Harness.Check(format.SelectedIndex == 0 && button.IsEnabled, "Full movie export must be enabled for an audio-only timeline.");
            Harness.Check(tracks.ItemsSource!.Cast<object>().Count() == 2, "Movie export must offer the individual audio track.");
            format.SelectedIndex = 1; Harness.Pump();
            Harness.Check(!button.IsEnabled && tracks.ItemsSource!.Cast<object>().Count() == 1, "Silent video needs a video track.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }
}
