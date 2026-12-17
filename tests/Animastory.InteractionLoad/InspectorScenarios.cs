using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using System.Reflection;
using Avalonia.Automation;

internal static partial class Scenarios
{
    public static void Inspector()
    {
        var number = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 50 };
        var starts = 0;
        var commits = 0;
        var cancels = 0;
        var handle = NumericScrub.Label(new TextBlock { Text = "Scale" }, number, 1,
            started: () => starts++, completed: commit => { if (commit) commits++; else cancels++; });
        IPointer? currentPointer = null;
        handle.PointerPressed += (_, e) => currentPointer = e.Pointer;
        var panel = new StackPanel { Width = 200, Spacing = 10, Children = { handle, number } };
        var window = Harness.Show(panel, 600, 400);
        try
        {
            var origin = handle.TranslatePoint(new Point(20, 15), window) ?? throw new InvalidOperationException("Missing scrub handle.");
            void Begin() { window.MouseMove(origin); window.MouseDown(origin, MouseButton.Left); }
            void Move(double dx) { window.MouseMove(origin + new Vector(dx, 0)); Harness.Pump(); }
            void End(double dx) { window.MouseUp(origin + new Vector(dx, 0), MouseButton.Left); Harness.Pump(); }

            Begin();
            for (var i = 0; i < 120; i++) Move(i * 2);
            Harness.Check(number.Value == 100, $"Long scrub must clamp to the maximum (value {number.Value}, starts {starts}).");
            End(600);
            Harness.Check(starts == 1 && commits == 1, "Release outside must finish one gesture.");
            Begin(); Move(-500);
            Harness.Check(number.Value == 0, "Scrub must clamp to the minimum.");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Harness.Pump();
            Harness.Check(number.Value == 100 && cancels == 1, "Escape must restore the pre-gesture value.");
            End(-500);
            Harness.Check(commits == 1, "Release after cancellation must not commit.");
            Begin(); Move(-40); Move(0); End(0);
            Harness.Check(number.Value == 100 && starts == 3 && commits == 2, "Returning to the origin must preserve the initial value.");
            Begin(); Move(-40); currentPointer?.Capture(null); Harness.Pump();
            Harness.Check(number.Value == 100 && cancels == 2, "Lost pointer capture must cancel and restore the value.");
            window.MouseUp(origin - new Vector(40, 0), MouseButton.Left); Harness.Pump();
            number.Value = 50;
            var edge = handle.TranslatePoint(new Point(handle.Bounds.Width - 2, 15), window)!.Value;
            window.MouseMove(edge); window.MouseDown(edge, MouseButton.Left);
            window.MouseMove(edge + new Vector(50, 0));
            window.MouseUp(edge + new Vector(50, 0), MouseButton.Left); Harness.Pump();
            var afterOutside = number.Value;
            Harness.Check(afterOutside > 50, "A quick drag starting at the edge must still apply when the pointer leaves the handle.");
            window.MouseMove(edge); window.MouseMove(edge + new Vector(-30, 0)); Harness.Pump();
            Harness.Check(number.Value == afterOutside, "Hover after release outside must not continue an old gesture.");
            Begin(); Move(-40); End(-40);
            Harness.Check(number.Value < afterOutside, "A new gesture must work after release outside.");
        }
        finally { window.Close(); }
    }

    public static void InspectorPersistence()
    {
        var path = Path.Combine(Harness.Directory, "inspector-project");
        var open = ProjectConnection.OpenLocalAsync("inspector", path);
        Harness.Wait(open);
        var project = open.Result;
        var editor = new TimelineEditor(new FakeBackend(), compact: false);
        var window = Harness.Show(editor.Inspector, 600, 700);
        try
        {
            editor.SetWorkspace(project.Timeline);
            var addTrack = project.Timeline!.EditAsync(doc => doc.AddTrack(MediaKind.Video)).AsTask();
            Harness.Wait(addTrack);
            var asset = new MediaAsset("test.mp4", "Test", MediaKind.Video, 4000, false);
            var place = editor.PlaceAssetAsync(asset, addTrack.Result.Id, 0);
            Harness.Wait(place);
            var id = place.Result.Id;
            Harness.Pump(); window.UpdateLayout();
            var label = editor.Inspector.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "X");
            var handle = label.GetVisualAncestors().OfType<Border>().First();
            var origin = handle.TranslatePoint(new Point(10, handle.Bounds.Height / 2), window)
                ?? throw new InvalidOperationException("Inspector scrub handle is not visible.");
            var historyBefore = project.Session.Actions.Count;
            window.MouseMove(origin); window.MouseDown(origin, MouseButton.Left);
            for (var i = 1; i <= 20; i++) { window.MouseMove(origin + new Vector(i * 2, 0)); Harness.Pump(); }
            Harness.RunFor(350);
            Harness.Check(project.Timeline.Snapshot().FindClip(id)!.Visual == ClipAppearance.Default,
                "A held inspector drag must not be persisted by the debounce timer.");
            Harness.Check(project.Session.Actions.Count == historyBefore, "A held gesture must not add history entries.");
            window.MouseUp(origin + new Vector(40, 0), MouseButton.Left); Harness.Pump();
            Harness.Wait(editor.FlushAppearancesAsync());
            var expected = project.Timeline.Snapshot().FindClip(id)!.Visual;
            Harness.Check(expected.X == .1, $"Released inspector drag should commit once (X={expected.X}).");
            Harness.Check(project.Session.Actions.Count == historyBefore + 1, "A released gesture must add exactly one history entry.");
            window.MouseMove(origin); window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(origin + new Vector(40, 0)); Harness.Pump();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Harness.Pump();
            Harness.Wait(editor.FlushAppearancesAsync());
            Harness.Check(project.Timeline.Snapshot().FindClip(id)!.Visual == expected, "Cancelled drag must leave committed appearance unchanged.");
            Harness.Check(project.Session.Actions.Count == historyBefore + 1, "Cancelling must not add history.");
            editor.SetWorkspace(null);
            Harness.Wait(project.DisposeAsync().AsTask());
            var reopen = ProjectConnection.OpenLocalAsync("inspector", path); Harness.Wait(reopen); project = reopen.Result;
            Harness.Check(project.Timeline!.Snapshot().FindClip(id)!.Visual == expected, "Reopened project must retain committed appearance.");
        }
        finally
        {
            editor.Dispose();
            Harness.Wait(project.DisposeAsync().AsTask());
            window.Close();
        }
    }

    public static void InspectorProjectSwitch()
    {
        var id = "inspector-switch-" + Guid.NewGuid().ToString("N")[..8];
        var view = new EditorView(new FakeBackend());
        var window = Harness.Show(view, 1280, 800);
        try
        {
            Harness.Wait(view.OpenFromProjectsAsync(id));
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var editor = (TimelineEditor)typeof(EditorView).GetField("timeline", flags)!.GetValue(view)!;
            var connection = (ProjectConnection)typeof(EditorView).GetField("connection", flags)!.GetValue(view)!;
            var addTrack = connection.Timeline!.EditAsync(doc => doc.AddTrack(MediaKind.Video)).AsTask(); Harness.Wait(addTrack);
            var asset = new MediaAsset("test.mp4", "Test", MediaKind.Video, 4000, false);
            var place = editor.PlaceAssetAsync(asset, addTrack.Result.Id, 0); Harness.Wait(place);
            var clipId = place.Result.Id;
            // Present the real inspector in a separate headless window while retaining the actual project lifecycle.
            var inspectorWindow = Harness.Show(editor.Inspector, 600, 700);
            try
            {
                Harness.Pump(); inspectorWindow.UpdateLayout();
                var label = editor.Inspector.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "X");
                var handle = label.GetVisualAncestors().OfType<Border>().First();
                var point = handle.TranslatePoint(new Point(10, handle.Bounds.Height / 2), inspectorWindow)!.Value;
                void DragStart() { inspectorWindow.MouseMove(point); inspectorWindow.MouseDown(point, MouseButton.Left); inspectorWindow.MouseMove(point + new Vector(40, 0)); Harness.Pump(); }
                DragStart(); inspectorWindow.MouseUp(point + new Vector(40, 0), MouseButton.Left); Harness.Pump();
                DragStart();
                Harness.Wait(view.OpenFromProjectsAsync(id + "-other"));
                Harness.Wait(view.OpenFromProjectsAsync(id));
                connection = (ProjectConnection)typeof(EditorView).GetField("connection", flags)!.GetValue(view)!;
                Harness.Check(connection.Timeline!.Snapshot().FindClip(clipId)!.Visual.X == .1,
                    "Switching project mid-gesture must save the preceding released gesture, not the unfinished gesture.");
            }
            finally { inspectorWindow.Close(); }
        }
        finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
    }

    public static void InspectorSlider()
    {
        var inspector = new InspectorAppearance();
        IPointer? sliderPointer = null;
        var begun = 0;
        var cancelled = 0;
        var committed = 0;
        inspector.GestureStarted += () => begun++;
        inspector.GestureCompleted += ok => { if (ok) committed++; else cancelled++; };
        var window = Harness.Show(inspector, 700, 500);
        try
        {
            var slider = inspector.GetVisualDescendants().OfType<Slider>().First();
            slider.AddHandler(InputElement.PointerPressedEvent, (_, e) => sliderPointer = e.Pointer,
                Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            var start = slider.TranslatePoint(new Point(slider.Bounds.Width * .23, slider.Bounds.Height / 2), window)!.Value;
            var end = slider.TranslatePoint(new Point(slider.Bounds.Width * .7, slider.Bounds.Height / 2), window)!.Value;
            window.MouseMove(start); window.MouseDown(start, MouseButton.Left); window.MouseMove(end); Harness.Pump();
            Harness.Check(begun == 1, "Slider press must begin a gesture.");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Harness.Pump();
            Harness.Check(slider.Value == 100 && cancelled == 1, "Escape must restore a slider's value.");
            window.MouseUp(end, MouseButton.Left); Harness.Pump();
            Harness.Check(committed == 0, "Slider release after cancellation must not commit.");
            window.MouseMove(start); window.MouseDown(start, MouseButton.Left); window.MouseMove(end); window.MouseUp(end, MouseButton.Left); Harness.Pump();
            Harness.Check(begun == 2 && committed == 1, "Slider release must commit exactly one gesture.");
            var before = slider.Value;
            window.MouseMove(start); window.MouseDown(start, MouseButton.Left); window.MouseMove(end); Harness.Pump();
            var captured = sliderPointer?.Captured?.GetType().Name ?? "none";
            sliderPointer?.Capture(null); Harness.Pump();
            Harness.Check(cancelled == 2 && slider.Value == before, $"Lost slider capture must cancel and restore the value (captured {captured}, cancelled {cancelled}, value {slider.Value}, before {before}).");
        }
        finally { window.Close(); }
    }

    public static void InspectorEscapePriority()
    {
        var view = new EditorView(new FakeBackend());
        var window = Harness.Show(view, 1280, 800);
        try
        {
            Harness.Wait(view.OpenFromProjectsAsync("escape-" + Guid.NewGuid().ToString("N")[..8]));
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var editor = (TimelineEditor)typeof(EditorView).GetField("timeline", flags)!.GetValue(view)!;
            var project = (ProjectConnection)typeof(EditorView).GetField("connection", flags)!.GetValue(view)!;
            var track = project.Timeline!.EditAsync(doc => doc.AddTrack(MediaKind.Video)).AsTask(); Harness.Wait(track);
            var asset = new MediaAsset("test.mp4", "Test", MediaKind.Video, 4000, false);
            var place = editor.PlaceAssetAsync(asset, track.Result.Id, 0); Harness.Wait(place);
            view.DesktopShowSection("Video"); Harness.Pump();
            var inspectorButton = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Inspector");
            var p = inspectorButton.TranslatePoint(new Point(inspectorButton.Bounds.Width / 2, inspectorButton.Bounds.Height / 2), window)!.Value;
            window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Harness.Pump(); window.UpdateLayout();
            var label = editor.Inspector.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "X");
            var handle = label.GetVisualAncestors().OfType<Border>().First();
            var origin = handle.TranslatePoint(new Point(10, handle.Bounds.Height / 2), window)!.Value;
            window.MouseMove(origin); window.MouseDown(origin, MouseButton.Left); window.MouseMove(origin + new Vector(40, 0)); Harness.Pump();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Harness.Pump();
            Harness.Check(editor.Inspector.IsEffectivelyVisible, "Escape during an inspector drag must cancel it before closing the pane.");
            Harness.Wait(editor.FlushAppearancesAsync());
            Harness.Check(project.Timeline.Snapshot().FindClip(place.Result.Id)!.Visual == ClipAppearance.Default,
                "Escape must revert the inspector preview without persisting it.");
        }
        finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
    }

    public static void InspectorAndClipActionsOnNarrowScreens()
    {
        foreach (var compact in new[] { true, false })
        {
            var id = compact ? "qa-touch-inspector-menu" : "qa-desktop-inspector-menu";
            SeedWorkspace(id, "Inspector menu fixture", 4000);
            var settingsPath = Path.Combine(Harness.Directory, id + ".json");
            var view = new EditorView(new FakeBackend(), AppSettings.Load(settingsPath), compact: compact);
            var window = Harness.Show(view, compact ? 320 : 810, 535);
            try
            {
                Harness.Wait(view.OpenFromProjectsAsync(id));
                view.DesktopShowSection("Video");
                window.UpdateLayout();
                var surface = view.GetVisualDescendants().OfType<TimelineSurface>().Single();
                Point ClipCenter() => surface.TranslatePoint(new Point(1200 * surface.PixelsPerMs,
                    TimelineSurface.RulerHeight + TimelineSurface.TrackHeight / 2), window)!.Value;
                Click(window, ClipCenter());
                Click(window, VisibleButton(view, "Inspector"));
                Harness.RunFor(180);
                window.UpdateLayout();
                Harness.Check(surface.IsEffectivelyVisible && surface.Selection is not null,
                    "Opening the inspector must retain the selected clip and keep the timeline visible.");
                CheckReachable("Play", "Import", "+ Track", "Snap to clip edges", "Close panel");

                if (compact) Click(window, VisibleButton(view, "Clip actions"));
                else Click(window, ClipCenter(), MouseButton.Right);
                var popup = window.OpenedPopups.Single(p => p.Child is MenuFlyoutPresenter);
                var menu = (MenuFlyoutPresenter)popup.Child!;
                Harness.RunFor(50);
                if (compact)
                {
                    var transport = VisibleButton(view, "Play");
                    var close = VisibleButton(view, "Close panel");
                    var tools = VisibleButton(view, "Clip actions");
                    var top = menu.PointToScreen(default).Y;
                    Harness.Check(top >= transport.PointToScreen(new Point(0, transport.Bounds.Height)).Y &&
                        top >= close.PointToScreen(new Point(0, close.Bounds.Height)).Y &&
                        menu.PointToScreen(new Point(0, menu.Bounds.Height)).Y <= tools.PointToScreen(default).Y,
                        "A mobile clip menu must stay below playback and the inspector close button, and above the timeline toolbar.");
                    var scroller = menu.GetVisualDescendants().OfType<ScrollViewer>().Single();
                    Harness.Check(scroller.Extent.Height > scroller.Viewport.Height,
                        "A short clip menu must scroll instead of covering the toolbars.");
                    var popupRoot = TopLevel.GetTopLevel(menu)!;
                    var start = scroller.TranslatePoint(new Point(scroller.Bounds.Width / 2, scroller.Bounds.Height * .76), popupRoot)!.Value;
                    var end = start - new Vector(0, scroller.Bounds.Height * .5);
                    var clipsBefore = surface.Document.Clips.ToArray();
                    using (var touch = popupRoot.TouchBegin(start, RawInputModifiers.None))
                    {
                        popupRoot.TouchMove(touch, end, RawInputModifiers.None);
                        popupRoot.TouchEnd(touch, end, RawInputModifiers.None);
                    }
                    Harness.RunFor(60);
                    Harness.Check(popup.IsOpen && scroller.Offset.Y > 0 && surface.Document.Clips.SequenceEqual(clipsBefore),
                        "A touch swipe must scroll clip actions without invoking one.");
                    scroller.ScrollToEnd();
                    Harness.RunFor(60);
                    var remove = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Remove clip"));
                    var last = remove.TranslatePoint(new Point(0, remove.Bounds.Height / 2), menu)!.Value;
                    Harness.Check(last.Y > 0 && last.Y < menu.Bounds.Height,
                        "The last clip action must scroll into view.");
                }
                popup.SetCurrentValue(Popup.IsOpenProperty, false);
                Harness.RunFor(50);
                CheckReachable("Play", "Import", "Snap to clip edges", "Close panel");
                if (compact)
                {
                    CheckReachable("Move (W)", "Rotate (E)", "Scale (R)", "Reset");
                    var inspector = view.GetVisualDescendants().OfType<InspectorAppearance>().Single();
                    var inspectorScroll = inspector.GetVisualAncestors().OfType<ScrollViewer>().First();
                    inspectorScroll.ScrollToEnd();
                    Harness.RunFor(50);
                    Harness.Check(inspectorScroll.Offset.Y > 0, "The Inspector must leave detailed controls scrollable.");
                    CheckReachable("Move (W)", "Rotate (E)", "Scale (R)", "Reset");
                    Click(window, VisibleButton(view, "Rotate (E)"));
                    Harness.RunFor(50);
                    Harness.Check(inspectorScroll.Offset.Y == 0,
                        "Picking a transform tool must bring its values back into view.");
                    Click(window, VisibleButton(view, "Move (W)"));
                    inspectorScroll.ScrollToEnd();
                    Harness.RunFor(50);
                    var timing = view.GetVisualDescendants().OfType<NumericUpDown>()
                        .Single(input => AutomationProperties.GetName(input) == "Timeline start seconds");
                    var field = timing.GetVisualDescendants().OfType<TextBox>().Single();
                    field.Focus();
                    window.Height = 407;
                    window.UpdateLayout();
                    Harness.RunFor(80);
                    CheckReachable("Play", "Clip actions", "Close panel");
                    var point = field.TranslatePoint(new Rect(field.Bounds.Size).Center, window)!.Value;
                    var hit = window.InputHitTest(point) as Visual;
                    Harness.Check(!surface.IsEffectivelyVisible && (hit == field || hit?.GetVisualAncestors().Contains(field) == true),
                        "A keyboard-sized viewport must keep the active inspector field and transport reachable.");
                    window.Height = 535;
                    window.UpdateLayout();
                    Harness.RunFor(60);
                    Harness.Check(surface.IsEffectivelyVisible && surface.Selection is not null,
                        "Timeline lanes must return to the same selection when the keyboard space is released.");
                    point = field.TranslatePoint(new Rect(field.Bounds.Size).Center, window)!.Value;
                    hit = window.InputHitTest(point) as Visual;
                    Harness.Check(hit == field || hit?.GetVisualAncestors().Contains(field) == true,
                        "The active timing field must remain readable when the keyboard closes.");
                }

                void CheckReachable(params string[] labels)
                {
                    foreach (var label in labels)
                    {
                        var button = view.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible &&
                            (AutomationProperties.GetName(button) == label || Equals(button.Content, label)));
                        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                        var hit = window.InputHitTest(point) as Visual;
                        Harness.Check(hit == button || hit?.GetVisualAncestors().Contains(button) == true,
                            $"The inspector must leave {label} reachable at {window.Bounds.Size}. Hit {hit?.GetType().Name} at {point}.");
                    }
                }
            }
            finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
        }
    }
}
