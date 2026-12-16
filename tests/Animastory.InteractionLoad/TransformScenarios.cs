using System.Reflection;
using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    private sealed class DelayedVideo : IMediaTransport, IMediaBackend
    {
        public readonly VlcVideoSurface Video = new(720);
        public bool SupportsVideoComposition => true;
        public Control Surface => Video;
        public long? PlaybackPositionMs => null;
        public event Action<string>? Failed { add { } remove { } }
        public void Open(string path, long positionMs, bool playing) => Video.FreezeFrames();
        public void Seek(long positionMs) => Video.FreezeFrames();
        public void SetPlaying(bool playing) { }
        public void Clear() => Video.Clear();
        public void Dispose() => Clear();
        private int lanes;
        public IMediaTransport CreateTransport(bool video) => video && lanes++ == 0 ? this : new FakeTransport();
        public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
        public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) =>
            Task.FromResult(new MediaPreview([new Bitmap(path)], []));
    }

    public static void PausedComposite()
    {
        var open = ProjectConnection.OpenLocalAsync("composite", Path.Combine(Harness.Directory, "composite"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var first = new MediaAsset("first", "first.mp4", MediaKind.Video, 4000, false);
        var second = first with { FileName = "second" };
        var overlay = new MediaAsset("overlay", "overlay.png", MediaKind.Video, 4000, false, IsStill: true);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(first))!);
        foreach (var asset in new[] { first, second, overlay }) File.WriteAllBytes(workspace.AssetPath(asset), png);
        Harness.Wait(workspace.EditAsync(doc =>
        {
            doc.Append(first);
            doc.Append(second);
            doc.Insert(overlay, doc.AddTrack(MediaKind.Video).Id, 4000);
            return true;
        }).AsTask());
        var backend = new DelayedVideo();
        var timeline = new TimelineEditor(backend, true);
        var window = Harness.Show(timeline.Preview, 390, 370);
        try
        {
            timeline.SetWorkspace(workspace);
            timeline.SetVisible(true);
            void Complete(bool current = true) => backend.Video.SetStill(new Bitmap(new MemoryStream(png)), current);
            bool OverlayVisible() => timeline.Preview.GetVisualDescendants().OfType<Image>().Any(i => i.IsVisible && i.Source is not null);
            Complete();
            Harness.RunFor(200);
            Harness.Check(!OverlayVisible(), "Opening frame should have no overlay.");
            timeline.Seek(4100);
            Harness.Check(backend.Video.PendingSeek && !OverlayVisible(), "Do not draw the new overlay over the outgoing video.");
            timeline.Seek(4500);
            Complete(false);
            Harness.Check(!OverlayVisible(), "An intermediate scrub result must not release the overlay.");
            Complete();
            Harness.Check(OverlayVisible(), "Present the overlay together with the requested frame.");
            timeline.Seek(3500);
            Harness.Check(OverlayVisible(), "Seeking back should hold the previous pair.");
            Complete();
            Harness.Check(!OverlayVisible(), "Release the overlay only with the earlier frame.");
            timeline.ShowGizmos(true);
            Harness.Pump();
            var gizmo = timeline.Preview.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetName(c) == "Preview transform");
            var center = gizmo.TranslatePoint(new Point(gizmo.Bounds.Width / 2, gizmo.Bounds.Height / 2), window)!.Value;
            void Finger(Vector from, Vector delta)
            {
                var p = center + from;
                using var touch = window.TouchBegin(p, RawInputModifiers.None);
                window.TouchMove(touch, p + delta * .75, RawInputModifiers.None);
                window.TouchEnd(touch, p + delta, RawInputModifiers.None);
                Harness.Wait(timeline.FlushAppearancesAsync());
            }
            ClipAppearance Visual() => workspace.Snapshot().Clips.Single(c => c.Asset == first).Visual;
            Finger(default, new Vector(2, 1));
            Harness.Check(timeline.HasSelectedClip && Visual() == ClipAppearance.Default, "A slightly unsteady tap selects without moving.");
            Finger(new Vector(68, 18), new Vector(48, -22));
            Harness.Check(Math.Abs(Visual().X * gizmo.Bounds.Width - 48) < 1 && Visual().Y == 0,
                "The extended horizontal touch target must lock Y and include the final pointer sample.");
            Finger(new Vector(48, 0), new Vector(104, -82));
            var edge = Visual();
            Harness.Check(edge.Y < -.25 && edge.X > .3, "The touch centre should freely move on both axes.");
            Finger(new Vector(152 - 68, -82 + 17), new Vector(-52, 30));
            Harness.Check(Visual().X < edge.X && Visual().Y == edge.Y, "The inward handle at the right edge must still lock Y.");
            timeline.SetGizmo(TimelineEditor.GizmoMode.Rotate);
            Finger(new Vector(100 - 70, -82), new Vector(73, 0));
            Harness.Check(Math.Abs(Visual().Rotation) < .1, "Releasing over the pivot must not reverse the layer.");
            Finger(new Vector(100 - 70, -82), new Vector(106, 0));
            Harness.Check(Math.Abs(Visual().Rotation) < .1, "Leaving the pivot on the far side must resume without a half turn.");
            Finger(new Vector(100 - 70, -82), new Vector(70, 70));
            Harness.Check(Math.Abs(Visual().Rotation + 90) < 1, "Touch must rotate through a quarter turn.");
            timeline.SetGizmo(TimelineEditor.GizmoMode.Scale);
            // After a -90° turn the horizontal handle resizes the local Y axis.
            Finger(new Vector(100 - 70, -82), new Vector(35, 14));
            Harness.Check(Visual().ScaleX == 1 && Math.Abs(Visual().ScaleY - .5) < .02, "The rotated Y handle must leave X unchanged.");
            Finger(new Vector(100, -82 + 70), new Vector(-9, -21));
            Harness.Check(Math.Abs(Visual().ScaleX - .7) < .02 && Math.Abs(Visual().ScaleY - .5) < .02, "The rotated X handle must leave Y unchanged.");
            var transform = ((Avalonia.Media.MatrixTransform)backend.Video.RenderTransform!).Matrix;
            Harness.Check(Math.Abs(transform.M12 + .7) < .02 && Math.Abs(transform.M21 - .5) < .02, "Stretch each local axis before rotating the preview.");
            // A thin rotated clip puts its white corner inside the coloured shaft's hit area.
            Finger(new Vector(100 - 70, -82), new Vector(56, 0));
            Finger(new Vector(100, -82 + 70), new Vector(0, -42));
            Harness.Check(Visual().ScaleX == .28 && Visual().ScaleY == .1, "Prepare a narrow rotated layer.");
            var corner = new Vector(-gizmo.Bounds.Height * .05, gizmo.Bounds.Width * .14);
            Finger(new Vector(100, -82) + corner, corner);
            Harness.Check(Math.Abs(Visual().ScaleX - .56) < .01 && Math.Abs(Visual().ScaleY - .2) < .01,
                "The white corner must stretch both dimensions even beside an axis.");
        }
        finally { window.Close(); timeline.Dispose(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void ScrollbarGestures()
    {
        var viewport = new ScrollViewer
        {
            Content = new Border { Width = 1400, Height = 1100 },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var window = Harness.Show(viewport, 600, 400);
        try
        {
            var bars = viewport.GetVisualDescendants().OfType<ScrollBar>().ToArray();
            Harness.Check(bars.Length == 2, "Both axes must be scrollable.");
            foreach (var bar in bars)
            {
                var vertical = bar.Orientation == Avalonia.Layout.Orientation.Vertical;
                var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
                var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
                window.MouseMove(center - (vertical ? new Vector(16, 0) : new Vector(0, 16)));
                Harness.RunFor(120);
                Harness.Check(bar.Classes.Contains("near") && bar.Padding == new Thickness(1), $"Approaching {bar.Orientation} bar must expand its thumb.");
                var before = viewport.Offset;
                window.MouseMove(center);
                window.MouseDown(center, MouseButton.Left);
                var moved = center + (vertical ? new Vector(0, 26) : new Vector(26, 0));
                window.MouseMove(moved);
                window.MouseUp(moved, MouseButton.Left);
                Harness.Pump();
                var after = viewport.Offset;
                Harness.Check(vertical ? after.Y > before.Y : after.X > before.X, $"Drag must increase {bar.Orientation} offset.");
                window.MouseWheel(moved, new Vector(0, -1), RawInputModifiers.None);
                Harness.Pump();
                Harness.Check(vertical ? viewport.Offset.Y > after.Y && viewport.Offset.X == after.X :
                    viewport.Offset.X > after.X && viewport.Offset.Y == after.Y, $"Wheel must follow the {bar.Orientation} bar.");
                window.MouseMove(new Point(140, 120));
                Harness.RunFor(120);
                Harness.Check(!bar.Classes.Contains("near") && bar.Padding != new Thickness(1), "Thumb must contract when moving away.");
            }
        }
        finally { window.Close(); }
    }

    public static void TransformHistory()
    {
        var view = new EditorView(new FakeBackend());
        var window = Harness.Show(view, 1240, 800);
        try
        {
            Harness.Wait(view.OpenFromProjectsAsync("transform-history"));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var timeline = (TimelineEditor)typeof(EditorView).GetField("timeline", flags)!.GetValue(view)!;
            var project = (ProjectConnection)typeof(EditorView).GetField("connection", flags)!.GetValue(view)!;
            var model = project.Timeline!;
            var asset = new MediaAsset("test.mp4", "Demo", MediaKind.Video, 4000, false);
            Directory.CreateDirectory(Path.GetDirectoryName(model.AssetPath(asset))!);
            File.WriteAllBytes(model.AssetPath(asset), [1]);
            var track = model.Snapshot().Tracks.First(t => t.Kind == MediaKind.Video);
            var place = timeline.PlaceAssetAsync(asset, track.Id, 0);
            Harness.Wait(place);
            var id = place.Result.Id;
            TimelineClip Clip() => model.Snapshot().FindClip(id)!;
            view.DesktopShowSection("Video");
            Harness.Pump();
            Click(window, VisibleButton(view, "Inspector"));
            Harness.RunFor(200);
            var gizmo = timeline.Preview.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetName(c) == "Preview transform");
            var surface = view.GetVisualDescendants().OfType<TimelineSurface>().Single();
            NumericUpDown Field(string name) => timeline.Inspector.GetVisualDescendants().OfType<NumericUpDown>().Single(n => AutomationProperties.GetName(n) == name);
            void Key(PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
            {
                window.KeyPressQwerty(key, mods);
                Harness.Pump();
            }
            void Undo() => Key(PhysicalKey.Z, RawInputModifiers.Control);
            void Drag(Control element, Vector offset, Vector delta)
            {
                var point = element.TranslatePoint(new Point(element.Bounds.Width / 2, element.Bounds.Height / 2) + offset, window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseMove(point + delta);
                Harness.Pump();
                window.MouseUp(point + delta, MouseButton.Left);
                Harness.Pump();
            }
            Harness.Check(Field("Position X").Value == 50 && Field("Position Y").Value == 50, "Default centre must be 50/50");
            surface.Focus();
            Key(PhysicalKey.W);
            Drag(gizmo, default, new Vector(50, -30));
            Harness.Check(Field("Position X").Value > 50 && Field("Position Y").Value > 50, "Moving to the upper right must increase both coordinates.");
            Undo();
            Harness.Check(Clip().Visual == ClipAppearance.Default && Field("Position X").Value == 50, "Undo before debounce restores the preview.");
            Key(PhysicalKey.Y, RawInputModifiers.Control);
            Harness.Check(Clip().Visual is { X: > 0, Y: < 0 }, "Ctrl+Y reapplies move.");
            var beforeDrag = Clip().Visual;
            var grip = gizmo.TranslatePoint(new Point(gizmo.Bounds.Width / 2 + 50, gizmo.Bounds.Height / 2 - 30), window)!.Value;
            using (var touch = window.TouchBegin(grip, RawInputModifiers.None))
            {
                window.TouchMove(touch, grip + new Vector(15, 20), RawInputModifiers.None);
                Harness.Pump();
                Harness.Check(timeline.HasPendingAppearance, "A second drag should preview a new position.");
                Undo();
                window.TouchEnd(touch, grip + new Vector(25, 30), RawInputModifiers.None);
                Harness.Pump();
            }
            Harness.Check(!timeline.HasPendingAppearance && Clip().Visual == beforeDrag && !view.CanRedoEdit,
                "Undo during a touch must cancel only that gesture and preserve the preceding edit.");
            Undo();
            Harness.Check(Clip().Visual == ClipAppearance.Default && view.CanRedoEdit, "The next undo must still reach the committed move.");
            Key(PhysicalKey.E);
            Drag(gizmo, new Vector(55, 0), new Vector(-55, 55));
            Harness.Wait(timeline.FlushAppearancesAsync());
            Harness.Check(Math.Abs(Clip().Visual.Rotation - 90) < 1, "E rotates the object by a quarter turn.");
            Undo();
            Key(PhysicalKey.R);
            Drag(gizmo, new Vector(55, 0), new Vector(-25, 19));
            Harness.Wait(timeline.FlushAppearancesAsync());
            Harness.Check(Clip().Visual.ScaleX is > .5 and < .6 && Clip().Visual.ScaleY == 1, "The red handle must only scale X.");
            Drag(gizmo, new Vector(0, -55), new Vector(20, 33));
            Harness.Wait(timeline.FlushAppearancesAsync());
            Harness.Check(Clip().Visual.ScaleX is > .5 and < .6 && Clip().Visual.ScaleY == .4, "The green handle must only scale Y.");
            Click(window, VisibleButton(view, "Undo"));
            Harness.Check(Clip().Visual.ScaleX is > .5 and < .6 && Clip().Visual.ScaleY == 1, "Global undo should only revert the second grip.");
            Click(window, VisibleButton(view, "Redo"));
            Harness.Check(Clip().Visual.ScaleY == .4, "Global redo should restore the stretch.");
            Undo();
            Undo();
            Harness.Check(Clip().Visual == ClipAppearance.Default, "A second undo restores both dimensions.");
            Field("Scale X percent").Value = 80;
            Field("Scale Y percent").Value = 40;
            Harness.Wait(timeline.FlushAppearancesAsync());
            Harness.Check(Clip().Visual.ScaleX == .8 && Clip().Visual.ScaleY == .4, "Separate numeric scale fields must reach the model.");
            Drag(gizmo, new Vector(0, 0), new Vector(30, 0));
            Harness.Wait(timeline.FlushAppearancesAsync());
            Harness.Check(Math.Abs(Clip().Visual.ScaleX / Clip().Visual.ScaleY - 2) < .001, "The centre grip must preserve the new proportions.");
            Undo(); Undo();
            Field("Opacity percent").Value = 30;
            Undo();
            Harness.Check(Clip().Visual.Opacity == 1, "Opacity should be undoable.");
            Key(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Check(Clip().Visual.Opacity == .3, "Shift+Ctrl+Z redoes opacity.");
            var label = timeline.Inspector.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Timeline start · s");
            var p = label.TranslatePoint(new Point(10, label.Bounds.Height / 2), window)!.Value;
            window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseMove(p + new Vector(40, 0)); Harness.Pump();
            Harness.Check(surface.TimingGhost?.StartMs == 1000 && Clip().StartMs == 0, "Drag should show a ghost without an edit.");
            view.DesktopUndo();
            window.MouseUp(p + new Vector(40, 0), MouseButton.Left); Harness.Pump();
            Harness.Check(surface.TimingGhost is null && Clip().StartMs == 0 && Clip().Visual.Opacity == .3,
                "Undo during a timing drag should discard the ghost and keep the previous opacity.");
            window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseMove(p + new Vector(40, 0)); Harness.Pump();
            window.MouseUp(p + new Vector(40, 0), MouseButton.Left); Harness.Pump();
            Harness.Check(surface.TimingGhost is null && Clip().StartMs == 1000, "Release commits one timing edit.");
            Undo();
            Harness.Check(Clip().StartMs == 0 && Clip().Visual.Opacity == .3, "Timing edit undo must preserve opacity.");
            timeline.Seek(2000);
            Click(window, VisibleButton(view, "Split at playhead"));
            Harness.Check(model.Snapshot().Clips.Count == 2, "Split icon acts at the playhead.");
            Undo();
            Harness.Check(model.Snapshot().Clips.Count == 1, "One undo must restore the entire split.");
            surface.Snapping = true;
            Harness.Check(surface.Snap(track.Id, 3970, 500) == 4000, "Magnet aligns to end.");
            surface.Snapping = false;
            Harness.Check(surface.Snap(track.Id, 3970, 500) == 3970, "Disabled magnet keeps requested time.");
            Click(window, VisibleButton(view, "Inspector"));
            Harness.RunFor(200); // The pane releases its column when its dismiss animation finishes.
            Harness.Check(!timeline.GizmosVisible, "Closing the inspector must hide the preview handles.");
            foreach (var section in new[] { "Script", "Media" })
            {
                view.DesktopShowSection(section);
                window.UpdateLayout();
                Harness.Pump();
                Click(window, VisibleButton(view, "Expand panel"));
                Harness.Check(!timeline.Tracks.IsEffectivelyVisible && !timeline.Preview.IsEffectivelyVisible, $"Expand must isolate {section}.");
                window.UpdateLayout();
                Click(window, VisibleButton(view, "Restore workspace"));
                Harness.Check(timeline.Tracks.IsEffectivelyVisible && timeline.Preview.IsEffectivelyVisible && timeline.Position == 2000, "Restore must preserve position.");
            }
        }
        finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
    }
}
