using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Reflection;

internal static partial class Scenarios
{
    public static void PreviewTransportLayout()
    {
        foreach (var compact in new[] { true, false })
        {
            var editor = new TimelineEditor(new FakeBackend(), compact);
            var window = Harness.Show(editor.Preview, compact ? 320 : 520, 285);
            try
            {
                var previous = editor.Preview.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Previous clip");
                var row = (Grid)previous.Parent!;
                var stacks = row.GetVisualDescendants().OfType<StackPanel>()
                    .Where(panel => panel.Children.Count is 2 or 3 && panel.Children.All(child => child is TextBlock))
                    .OrderBy(panel => panel.TranslatePoint(default, row)!.Value.X).ToArray();
                Harness.Check(row.RowDefinitions.Count <= 1 && stacks.Length == 2 &&
                    stacks[0].Children.Count == 3 && stacks[1].Children.Count == 2,
                    "Resolution, fps and aspect ratio must share the transport row with both timecode labels.");
                var rowHeight = row.Bounds.Height;
                foreach (var stack in stacks)
                {
                    var origin = stack.TranslatePoint(default, row)!.Value;
                    Harness.Check(origin.Y >= 0 && origin.Y + stack.Bounds.Height <= rowHeight + .5 && stack.Bounds.Width >= 55,
                        $"Metadata must fit beside transport. Compact={compact}, stack={stack.Bounds}, row={row.Bounds}, controls={string.Join(", ", row.Children.Select(control => control.Bounds))}.");
                }
            }
            finally { window.Close(); editor.Dispose(); }
        }
    }

    public static void FitWholeTimelineFromEditor()
    {
        foreach (var compact in new[] { false, true })
        {
            var id = compact ? "fit-pocket" : "fit-desktop";
            const long duration = 1200000;
            const long time = 780000;
            SeedWorkspace(id, "Overview fit fixture", duration);
            var editor = new EditorView(new FakeBackend(), compact: compact);
            var window = Harness.Show(editor, compact ? 320 : 1000, 700);
            try
            {
                Harness.Wait(editor.OpenFromProjectsAsync(id));
                Harness.Wait(editor.RunAutomationAsync(new EditorCommand("seek", Project: id, TimeMs: time), CancellationToken.None));
                Harness.Pump();
                var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single(surface => surface.IsEffectivelyVisible);
                WaitUntil(() => surface.ViewStart > 0);
                var fit = VisibleButton(editor, "Fit timeline");
                var anchor = fit.TranslatePoint(default, window)!.Value;
                Harness.Check(anchor.X >= 0 && anchor.X + fit.Bounds.Width <= window.Bounds.Width &&
                    (!compact || fit.Bounds.Height >= 44), "Fit must remain visible and tappable beside the mobile transport.");
                Click(window, fit);
                Harness.Check(surface.ViewStart == 0 && duration * surface.PixelsPerMs <= surface.ViewWidth,
                    "Fit must show the whole timeline, even beyond the old minimum zoom.");
                var fitted = surface.PixelsPerMs;
                if (compact) Click(window, VisibleButton(editor, "Zoom in timeline"));
                else window.MouseWheel(surface.TranslatePoint(new Point(150, 42), window)!.Value, new Vector(0, 1));
                Harness.Check(surface.PixelsPerMs > fitted && surface.PixelsPerMs < fitted * 3,
                    "Zooming in from Overview must stay gradual.");
                var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(read);
                var state = System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
                Harness.Check(state.GetProperty("positionMs").GetInt64() == time && !editor.HasUnsavedChanges,
                    "Changing the viewport must leave the project and playhead intact.");
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }

    public static void MobileTimelineToolsFromProjects()
    {
        const string id = "qa-mobile-tools";
        SeedWorkspace(id, "Tool fixture", 2000);
        var fixture = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
        Harness.Wait(fixture);
        var place = fixture.Result.Timeline!.EditAsync(doc =>
        {
            var source = doc.Clips.Single();
            return doc.InsertCopy(source, doc.TrackFor(source), 6000);
        }).AsTask();
        Harness.Wait(place);
        Harness.Wait(fixture.Result.DisposeAsync().AsTask());
        var editor = new EditorView(new FakeBackend(), AppSettings.Load(Path.Combine(Harness.Directory, id + ".json")), compact: true);
        var window = Harness.Show(editor, 320, 620);
        try
        {
            Harness.Wait(editor.DesktopShowProjectsAsync());
            var search = editor.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Search projects");
            search.Text = id;
            Harness.Pump();
            window.UpdateLayout();
            Click(window, ProjectCardInView(window, editor, id));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!editor.DesktopHasProject && DateTime.UtcNow < deadline) Harness.RunFor(20);
            window.UpdateLayout();
            Harness.RunFor(50);
            var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
            Harness.Check(surface.IsEffectivelyVisible, "A populated project should open directly on its mobile timeline.");
            var tape = surface.Document.Clips.Single(clip => clip.StartMs == 0);
            var video = surface.Document.TrackFor(tape);
            var audio = surface.Rows.Single(row => row.Kind == MediaKind.Audio).Id;
            Tap(video, 900);
            Harness.Check(surface.Selection == tape.Id, "Select a clip by touch.");
            var split = VisibleButton(editor, "Split at playhead");
            var zoomIn = VisibleButton(editor, "Zoom in timeline");
            var tools = new[] { "Import", "+ Track", "Snap to clip edges", "Split at playhead",
                "Clip actions", "Zoom out timeline", "Zoom in timeline" }.Select(name => VisibleButton(editor, name));
            foreach (var button in tools)
            {
                var position = button.TranslatePoint(default, window)!.Value;
                Harness.Check(button.Bounds.Width >= 44 && button.Bounds.Height >= 44 &&
                    position.X >= 0 && position.X + button.Bounds.Width <= window.Bounds.Width,
                    $"The mobile toolbar must expose an unclipped touch target for {AutomationProperties.GetName(button)}.");
            }
            window.Width = 300;
            window.UpdateLayout();
            Harness.RunFor(50);
            Harness.Check(!HasButton("Split at playhead") && HasButton("Clip actions") && HasButton("Zoom in timeline"),
                "A narrower viewport keeps the clip menu and zoom available.");
            window.Width = 320;
            window.UpdateLayout();
            Harness.RunFor(50);

            var scale = surface.PixelsPerMs;
            Click(window, zoomIn);
            Harness.Check(surface.PixelsPerMs > scale, "Timeline zoom must remain directly accessible.");
            Click(window, VisibleButton(editor, "Zoom out timeline"));
            Click(window, split);
            Harness.RunFor(80);
            Harness.Check(surface.Document.Clips.Count == 3, "The compact toolbar can split the selected clip.");
            Click(window, VisibleButton(editor, "Undo"));
            Harness.RunFor(80);
            Harness.Check(surface.Document.Clips.Count == 2, "Undo remains available after using a touch tool.");

            Tap(video, 900);
            if (surface.Selection is null) Tap(video, 900);
            Click(window, VisibleButton(editor, "Clip actions"));
            var popup = window.OpenedPopups.Single();
            var menu = (MenuFlyoutPresenter)popup.Child!;
            var copy = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Copy"));
            Harness.Check(copy.IsEnabled, "Copy must be available in the selected clip menu.");
            Harness.Check(menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "Split at playhead")),
                "The clip menu keeps Split available when space is too narrow for its button.");
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            Tap(audio, 2400);
            Harness.Check(surface.Selection is null && !HasButton("Paste"), "Paste must stay hidden on an incompatible lane.");
            Tap(video, 2400);
            Harness.Check(surface.Selection is null && !HasButton("Clip actions") && HasButton("Paste"),
                "An empty compatible lane must offer paste directly.");
            Click(window, VisibleButton(editor, "Paste"));
            Harness.RunFor(80);
            Harness.Check(surface.Document.Clips.Count == 3 &&
                surface.Document.Clips.Any(clip => Math.Abs(clip.StartMs - 2400) <= 16 && surface.Document.TrackFor(clip) == video),
                "Paste must insert on the chosen lane at the playhead.");

            Harness.Wait(editor.DesktopShowProjectsAsync());
            editor.CloseProjects();
            Harness.Check(surface.IsEffectivelyVisible && surface.Document.Clips.Count == 3,
                "Returning through Projects must keep the active timeline and edits.");

            bool HasButton(string name) => editor.GetVisualDescendants().OfType<Button>()
                .Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
            void Tap(Guid track, long ms)
            {
                var row = surface.Rows.ToList().FindIndex(entry => entry.Id == track);
                var point = surface.TranslatePoint(new Point(ms * surface.PixelsPerMs,
                    TimelineSurface.RulerHeight + (row + .5) * TimelineSurface.TrackHeight), window)!.Value;
                using var touch = window.TouchBegin(point, RawInputModifiers.None);
                window.TouchEnd(touch, point, RawInputModifiers.None);
                Harness.Pump();
            }
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void ShortClipGrips()
    {
        var open = ProjectConnection.OpenLocalAsync("short-grips", Path.Combine(Harness.Directory, "short-grips"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var seed = workspace.EditAsync(doc =>
        {
            var asset = new MediaAsset("demo.mp4", "Demo", MediaKind.Video, 4000, false);
            var main = doc.Tracks.First(t => t.Kind == MediaKind.Video).Id;
            var top = doc.AddTrack(MediaKind.Video).Id;
            var clip = doc.Insert(asset, main, 0);
            doc.TrimEnd(clip.Id, 180);
            doc.Insert(asset, main, 5000);
            return (main, top, clip.Id);
        }).AsTask();
        Harness.Wait(seed);
        var (main, top, id) = seed.Result;
        var editor = new TimelineEditor(new FakeBackend(), true);
        var window = Harness.Show(editor.Tracks, 390, 320);
        try
        {
            editor.SetWorkspace(workspace);
            editor.SnapEnabled = false;
            window.UpdateLayout();
            Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            Point At(Guid track, double x, double y = 33)
            {
                var row = surface.Rows.ToList().FindIndex(t => t.Id == track);
                return surface.TranslatePoint(new Point(x, TimelineSurface.RulerHeight + row * TimelineSurface.TrackHeight + y), window)!.Value;
            }
            TimelineClip Current() => workspace.Snapshot().FindClip(id)!;
            void Drag(Point from, Point to, bool hold = false)
            {
                using var pointer = window.TouchBegin(from, RawInputModifiers.None);
                if (hold) Harness.RunFor(590);
                window.TouchMove(pointer, to, RawInputModifiers.None);
                window.TouchEnd(pointer, to, RawInputModifiers.None);
                Harness.Pump();
            }
            Drag(At(main, 16, 10), At(main, 16, 10));
            Harness.Check(surface.Selection == id, "Tap just beside the sub-60 dp clip to select it.");
            Drag(At(main, 60), At(top, 84));
            Harness.Check(Current().StartMs == 300 && Current().TrackId == top && Current().LengthMs == 180,
                "The centre grip must move a 180 ms clip from the viewport edge.");
            Drag(At(top, 20), At(top, 44), hold: true);
            var trimmed = Current();
            Harness.Check(trimmed is { StartMs: 390, InMs: 90, LengthMs: 90 }, "A held leading grip must trim with finer control and preserve the end.");
            Drag(At(top, 100), At(top, 28));
            Harness.Check(Current().LengthMs == 34 && Current().StartMs == trimmed.StartMs,
                "An overshoot on the trailing grip must stop at a complete frame.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void TimelineGestureHistory()
    {
        foreach (var mobile in new[] { true, false })
        {
            var editor = new EditorView(new FakeBackend(), compact: mobile);
            var window = Harness.Show(editor, mobile ? 410 : 1100, 850);
            try
            {
                Harness.Wait(editor.OpenFromProjectsAsync(mobile ? "touch-history" : "mouse-history"));
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var timeline = (TimelineEditor)typeof(EditorView).GetField("timeline", flags)!.GetValue(editor)!;
                var project = (ProjectConnection)typeof(EditorView).GetField("connection", flags)!.GetValue(editor)!;
                var model = project.Timeline!;
                var main = model.Snapshot().Tracks.First(t => t.Kind == MediaKind.Video).Id;
                var top = timeline.AddTrackAsync(MediaKind.Video);
                Harness.Wait(top);
                var upper = top.Result.Id;
                var bed = timeline.PlaceAssetAsync(new MediaAsset("long.mp4", "Long", MediaKind.Video, 4000, false), main, 0);
                Harness.Wait(bed);
                var insert = timeline.PlaceAssetAsync(new MediaAsset("short.mp4", "Short", MediaKind.Video, 2000, false), upper, 500);
                Harness.Wait(insert);
                editor.DesktopShowSection("Video");
                Harness.RunFor(180);
                var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
                var bar = editor.GetVisualDescendants().OfType<WorkspaceToolbar>().Single();
                TimelineClip? Current() => model.Snapshot().FindClip(insert.Result.Id);
                Guid? ActiveTrack() => (typeof(TimelineEditor).GetField("selectedTrack", flags)!.GetValue(timeline) as TimelineTrack)?.Id;
                Point At(Guid track, long ms)
                {
                    var row = surface.Rows.ToList().FindIndex(t => t.Id == track);
                    return surface.TranslatePoint(new Point(ms * surface.PixelsPerMs,
                        TimelineSurface.RulerHeight + (row + .5) * TimelineSurface.TrackHeight), window)!.Value;
                }
                void Drag(Point from, Point to, bool cancel = false)
                {
                    if (mobile)
                    {
                        using var pointer = window.TouchBegin(from, RawInputModifiers.None);
                        window.TouchMove(pointer, to, RawInputModifiers.None);
                        if (cancel) editor.DesktopUndo();
                        window.TouchEnd(pointer, to, RawInputModifiers.None);
                    }
                    else
                    {
                        window.MouseMove(from); window.MouseDown(from, MouseButton.Left);
                        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                        if (cancel) window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                        window.MouseUp(to, MouseButton.Left);
                    }
                    Harness.Pump();
                }

                if (mobile)
                {
                    timeline.SnapEnabled = true;
                    Drag(At(upper, 1000), At(main, 1075));
                    Harness.Check(Current()?.TrackId == main && Current()?.StartMs == 500,
                        "A small amount of finger drift during a vertical move should preserve sync.");
                    Click(window, bar.Undo);
                    timeline.SnapEnabled = false;
                    Drag(At(upper, 1000), At(main, 1075));
                    Harness.Check(Current()?.StartMs == 575, "With snap off the same vertical gesture must keep the actual offset.");
                    Click(window, bar.Undo);
                    timeline.SnapEnabled = true;
                }
                Drag(At(upper, 1500), At(main, 2000));
                Harness.Check(Current()?.TrackId == main && model.Snapshot().Clips.Count == 3, $"Overwrite by {(mobile ? "touch" : "mouse")} splits the bed.");
                timeline.Seek(2800);
                Click(window, bar.Undo);
                Harness.Check(Current() == insert.Result && model.Snapshot().FindClip(bed.Result.Id) == bed.Result &&
                    model.Snapshot().Clips.Count == 2, "Undo restores both affected clips and removes the split.");
                Harness.Check(ActiveTrack() == upper, "The active lane must follow the selected clip back after undo.");
                Harness.Check(timeline.Position == 2300, "Undo keeps the same source frame in view when the clip moves away from the playhead.");
                Click(window, bar.Redo);
                Harness.Check(ActiveTrack() == main && Current()?.StartMs == 1000, "Redo reselects the destination lane.");
                Drag(At(main, 2000), At(upper, 1000), cancel: true);
                Harness.Check(Current()?.TrackId == main && !editor.CanRedoEdit, "Undo while dragging cancels just the preview.");
                Drag(At(main, 2950), At(main, 2450));
                Harness.Check(Current()?.EndMs == 2500 && timeline.Position == 2467, "Trim preview must land on the last rendered frame.");
                Click(window, bar.Undo);
                Harness.Check(Current()?.EndMs == 3000, "Undo restores the trimmed end.");
                Click(window, bar.Redo);
                Harness.Check(Current()?.EndMs == 2500, "Redo reapplies only the trim.");
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }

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
