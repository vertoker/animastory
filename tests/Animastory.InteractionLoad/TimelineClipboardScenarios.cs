using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void TimelineKeyboardOnOccupiedTrack()
    {
        const string id = "lesson-keyboard";
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var open = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(open);
        var project = open.Result;
        var setup = project.Timeline!.EditAsync(doc =>
        {
            var video = doc.Append(new MediaAsset("intro", "Intro", MediaKind.Video, 12200, false));
            doc.Append(new MediaAsset("lesson", "Lesson", MediaKind.Video, 183800, false));
            var audio = doc.Append(new MediaAsset("music", "Music", MediaKind.Audio, 196000, true));
            return (video.Id, Audio: audio.Id);
        }).AsTask();
        Harness.Wait(setup);
        Harness.Wait(project.DisposeAsync().AsTask());
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1240, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Media");
            Harness.Pump();
            var controls = editor.GetVisualDescendants().ToArray();
            var surface = controls.OfType<TimelineSurface>().Single();
            var cursor = controls.OfType<TimelineSurface.PlayheadOverlay>().First();
            var scroll = surface.GetVisualAncestors().OfType<ScrollViewer>().First();
            ClickAt(window, surface, new Point(205, TimelineSurface.RulerHeight + 20));
            var at = cursor.Position;
            Harness.Check(surface.Selection == setup.Result.Id && at > 0, "A body click selects and seeks.");
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Harness.Check(cursor.Position * 30 / 1000 == at * 30 / 1000 + 1, "Right must advance one displayed frame.");
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Harness.Check(cursor.Position * 30 / 1000 == at * 30 / 1000, "Left must return to the same displayed frame.");
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Harness.Check(surface.Selection == setup.Result.Audio, "Down selects the clip under the playhead.");
            window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Harness.Check(surface.Selection == setup.Result.Id, "Up reselects the video.");
            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
            var jump = editor.RunAutomationAsync(new EditorCommand("seek", Project: id, TimeMs: 196000), CancellationToken.None);
            Harness.Wait(jump);
            window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
            WaitUntil(() => cursor.Position == 196000 && surface.Document.DurationMs == 208200);
            Harness.RunFor(120);
            var start = cursor.Position * surface.PixelsPerMs - scroll.Offset.X;
            Harness.Check(start >= 0 && start + 12200 * surface.PixelsPerMs <= scroll.Viewport.Width + 1,
                "The full pasted intro should be visible when it fits.");
            window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
            WaitUntil(() => cursor.Position == 208200);
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            WaitUntil(() => editor.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text == "Saved locally" && t.IsEffectivelyVisible));
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        var reopen = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(reopen);
        var saved = reopen.Result;
        try
        {
            var result = saved.Timeline!.Snapshot();
            Harness.Check(result.Clips.Count == 5 && result.DurationMs == 220400,
                "Reopening must retain the paste and the duplicate without changing existing clips.");
        }
        finally { Harness.Wait(saved.DisposeAsync().AsTask()); }
    }

    public static void TimelineClipboardScroll()
    {
        var path = Path.Combine(Harness.Directory, "timeline-clipboard-scroll");
        var open = ProjectConnection.OpenLocalAsync("timeline-clipboard-scroll", path);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var setup = workspace.EditAsync(doc => doc.Append(
            new MediaAsset("long.mp4", "Long", MediaKind.Video, 120000, false))).AsTask();
        Harness.Wait(setup);
        var original = setup.Result;
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 800, 400);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var scroll = surface.GetVisualAncestors().OfType<ScrollViewer>().First();
            var point = surface.TranslatePoint(new Point(2600 * surface.PixelsPerMs, TimelineSurface.RulerHeight + 20), window)!.Value;
            Click(window, point);
            Harness.Check(surface.IsFocused && editor.CopySelectedClip(), "The selected source must retain timeline focus and copy.");
            editor.ShortcutLabel = command => command switch { AppCommand.Copy => "Ctrl+C", AppCommand.Paste => "Ctrl+V", AppCommand.Split => "Ctrl+K", _ => "" };
            Click(window, point, MouseButton.Right);
            var menu = (MenuFlyout)typeof(TimelineEditor).GetField("clipActions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;
            var rows = menu.ItemsSource!.Cast<object>().OfType<MenuItem>().Select(item => (Grid)item.Header!).ToArray();
            var shortcuts = rows.Select(row => row.Children.OfType<TextBlock>().ToArray())
                .ToDictionary(labels => labels[0].Text!, labels => labels[1].Text);
            Harness.Check(shortcuts["Copy"] == "Ctrl+C" && shortcuts["Paste"] == "Ctrl+V" &&
                shortcuts["Split at playhead"] == "Ctrl+K" && rows.All(row => row.ColumnDefinitions.Count == 2),
                "Context actions must show configured shortcuts in an aligned column.");
            menu.Hide(); Harness.Pump();
            Harness.Check(editor.RunShortcut(AppCommand.DuplicateClip, false), "Duplicate must run.");
            WaitUntil(() => workspace.Snapshot().Clips.Count == 2 && editor.Position == 120000 && scroll.Offset.X > 0);
            Harness.RunFor(120);
            var duplicate = workspace.Snapshot().Clips.Single(clip => clip.Id != original.Id);
            Harness.Check(surface.Selection == duplicate.Id && surface.IsFocused, "Duplicate must select the new clip without stealing focus.");
            Harness.Check(duplicate.StartMs * surface.PixelsPerMs >= scroll.Offset.X &&
                duplicate.StartMs * surface.PixelsPerMs <= scroll.Offset.X + scroll.Viewport.Width * .3,
                "The start of the duplicate must leave room to see and edit the inserted content.");
            editor.Seek(240000);
            Harness.Check(editor.PasteSelectedClip(), "Clipboard must survive duplication.");
            WaitUntil(() => workspace.Snapshot().Clips.Count == 3 && editor.Position == 240000 && scroll.Offset.X > 15000);
            Harness.RunFor(120);
            var pasted = workspace.Snapshot().Clips.Single(clip => clip.Id != original.Id && clip.Id != duplicate.Id);
            Harness.Check(surface.Selection == pasted.Id && surface.IsFocused, "Paste must select the new clip and retain focus.");
            Harness.Check(pasted.StartMs * surface.PixelsPerMs >= scroll.Offset.X &&
                pasted.StartMs * surface.PixelsPerMs <= scroll.Offset.X + scroll.Viewport.Width * .3,
                "The inserted clip must not be a narrow sliver at the edge of the viewport.");
            Harness.Check(editor.JumpToLinkedClip(original.Id), "Link to the original must navigate.");
            WaitUntil(() => editor.Position == 0 && scroll.Offset.X == 0 && surface.Selection == original.Id);
            Harness.Check(editor.JumpToLinkedClip(pasted.Id), "Link to the pasted clip must navigate.");
            WaitUntil(() => editor.Position == pasted.StartMs && surface.Selection == pasted.Id &&
                pasted.StartMs * surface.PixelsPerMs >= scroll.Offset.X &&
                pasted.StartMs * surface.PixelsPerMs < scroll.Offset.X + scroll.Viewport.Width);
        }
        finally { editor.Dispose(); window.Close(); }
    }

    public static void TimelineClipboard()
    {
        var path = Path.Combine(Harness.Directory, "timeline-clipboard");
        var open = ProjectConnection.OpenLocalAsync("timeline-clipboard", path);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var setup = workspace.EditAsync(doc =>
        {
            var clip = doc.Append(new MediaAsset("test.mp4", "Fixture", MediaKind.Video, 4000, false));
            doc.SetAppearance(clip.Id, new ClipAppearance(.8, .2, 0, .5));
            doc.TrimStart(clip.Id, 1000);
            return clip.Id;
        }).AsTask();
        Harness.Wait(setup);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Tracks, 1100, 400);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var point = surface.TranslatePoint(new Point(1500 * surface.PixelsPerMs, TimelineSurface.RulerHeight + 20), window)!.Value;
            Click(window, point);
            Harness.Check(editor.CopySelectedClip(), "Selected clip must copy.");
            Harness.Check(editor.RunShortcut(AppCommand.DuplicateClip, false), "Selected clip must duplicate.");
            WaitUntil(() => workspace.Snapshot().Clips.Count == 2);
            var duplicate = workspace.Snapshot().Clips.Single(clip => clip.Id != setup.Result);
            Harness.Check(duplicate.StartMs == 4000 && duplicate.InMs == 1000 && duplicate.LengthMs == 3000 && duplicate.Visual.Opacity == .5,
                "Duplicate must follow the source and preserve trim and appearance.");
            editor.Seek(2000);
            Harness.Check(editor.PasteSelectedClip(), "Copied clip must paste on its selected track.");
            WaitUntil(() => workspace.Snapshot().Clips.Count == 3);
            var pasted = workspace.Snapshot().Clips.Single(clip => clip.Id != setup.Result && clip.Id != duplicate.Id);
            Harness.Check(pasted.StartMs == 2000 && pasted.InMs == 1000 && pasted.Visual.Opacity == .5,
                "Paste must overwrite at the playhead and preserve the copied range and appearance.");
            Harness.Check(workspace.Snapshot().FindClip(setup.Result)?.EndMs == 2000 &&
                workspace.Snapshot().FindClip(duplicate.Id)?.StartMs == 5000 && workspace.Snapshot().FindClip(duplicate.Id)?.InMs == 2000,
                "Paste must leave the adjacent original source ranges intact.");
        }
        finally { editor.Dispose(); window.Close(); }
    }
}
