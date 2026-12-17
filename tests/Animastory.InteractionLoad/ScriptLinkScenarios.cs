using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ReturnFromLinkedShot()
    {
        foreach (var compact in new[] { false, true })
        {
            var id = compact ? "linked-shot-mobile" : "linked-shot-desktop";
            var open = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
            Harness.Wait(open);
            var source = open.Result;
            var before = string.Concat(Enumerable.Repeat("A line of the storyboard.\n\n", 48));
            const string shot = "The rain has stopped.";
            source.Project.Append(before + shot + "\n\n" + before);
            var insert = source.Timeline!.EditAsync(document => document.Insert(
                new MediaAsset("rain.png", "rain.png", MediaKind.Video, 5000, false, IsStill: true),
                TimelineDocument.MainVideo.Id, 120_000)).AsTask();
            Harness.Wait(insert);
            source.Project.AttachClip(before.Length, shot.Length, insert.Result.Id, insert.Result.Asset.Name);
            Harness.Wait(source.DisposeAsync().AsTask());

            var editor = new EditorView(new FakeBackend(), compact);
            var window = Harness.Show(editor, compact ? 320 : 1180, compact ? 580 : 760);
            try
            {
                Harness.Wait(editor.OpenFromProjectsAsync(id));
                editor.DesktopShowSection("Script");
                Harness.Pump();
                Click(window, Button("Expand panel"));
                var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
                script.CaretOffset = before.Length + 5;
                script.ScrollToLine(script.Document.GetLineByOffset(script.CaretOffset).LineNumber);
                Harness.Pump();
                var offset = script.VerticalOffset;
                Harness.Check(offset > 400, "The test must start in the middle of a long script.");

                Click(window, Button("Linked to script rain.png"));
                WaitUntil(() => editor.GetVisualDescendants().OfType<TimelineSurface>().Any(surface => surface.IsEffectivelyVisible));
                var active = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(active);
                var state = System.Text.Json.JsonSerializer.SerializeToElement(active.Result);
                Harness.Check(state.GetProperty("positionMs").GetInt64() == 120_000 &&
                    state.GetProperty("workspace").GetString() == (compact ? "Video" : "Script"),
                    "The linked shot must reveal the timeline and seek to its exact start.");

                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                WaitUntil(() => script.IsEffectivelyVisible && Math.Abs(script.VerticalOffset - offset) < 3 &&
                    !editor.GetVisualDescendants().OfType<TimelineSurface>().Any(surface => surface.IsEffectivelyVisible));
                Harness.Check(script.CaretOffset == before.Length + 5 && Button("Restore workspace").IsEffectivelyVisible,
                    "Back must return to the same script caret, scroll position, and fullscreen view.");
                Harness.Check(!editor.GetVisualDescendants().OfType<TimelineSurface>().Any(surface => surface.IsEffectivelyVisible),
                    "Closing the linked shot must restore the writing layout.");

                Button Button(string name) => editor.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }

    public static void LinkClipFromScriptCaret()
    {
        const string text = "# Opening\n\nOne line of the shot\nfollowed by a second line.\n\nNext shot.";
        const string paragraph = "One line of the shot\nfollowed by a second line.";
        var id = "link-from-caret";
        var opening = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
        Harness.Wait(opening);
        var source = opening.Result;
        source.Project.Append(text);
        var insert = source.Timeline!.EditAsync(timeline => timeline.Append(
            new MediaAsset("frame.png", "frame.png", MediaKind.Video, 5000, false, IsStill: true))).AsTask();
        Harness.Wait(insert);
        Harness.Wait(source.DisposeAsync().AsTask());

        var editor = new EditorView(new FakeBackend(), compact: true);
        var window = Harness.Show(editor, 320, 680);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            var link = editor.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Link clip to script");
            var bounds = link.TranslatePoint(default, window)!.Value;
            Harness.Check(bounds.X >= 0 && bounds.X + link.Bounds.Width <= window.Bounds.Width && link.Bounds.Width >= 44,
                "The link action must be fully visible and tappable on a narrow display.");
            script.CaretOffset = text.IndexOf("One line", StringComparison.Ordinal) + paragraph.Length;
            ChooseClip();
            var strip = editor.GetLogicalDescendants().OfType<Border>().Single(x => AutomationProperties.GetName(x) == "Script links");
            Harness.Check(strip.IsVisible && strip.Bounds.Height >= 44,
                "The linked shot must be accessible even with the cursor at the end of that paragraph.");
            var next = text.IndexOf("Next shot", StringComparison.Ordinal);
            script.Select(next, 4);
            ChooseClip();
            var state = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(state);
            var ranges = System.Text.Json.JsonSerializer.SerializeToElement(state.Result).GetProperty("links")
                .EnumerateArray().Select(entry => (entry.GetProperty("Start").GetInt32(), entry.GetProperty("Length").GetInt32())).ToArray();
            Harness.Check(ranges.Contains((text.IndexOf("One line", StringComparison.Ordinal), paragraph.Length)) &&
                ranges.Contains((next, 4)) && ranges.Length == 2,
                "The caret must link the whole paragraph and an explicit selection must link only the selected text.");

            void ChooseClip()
            {
                Harness.Pump();
                Click(window, link);
                var popup = window.OpenedPopups.Single();
                var menu = (MenuFlyoutPresenter)popup.Child!;
                Harness.RunFor(50);
                Harness.Check(menu.Bounds.Width > 100 && menu.Bounds.Height >= 24, "The clip menu must render a visible choice.");
                menu.Items.OfType<MenuItem>().Single().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                popup.SetCurrentValue(Popup.IsOpenProperty, false);
                Harness.Pump();
            }
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void ScriptClipStrip()
    {
        var id = "script-links-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var opening = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(opening);
        var source = opening.Result;
        source.Project.Append("First paragraph with linked words.\n\nSecond paragraph remains editable.");
        var create = source.Timeline!.EditAsync(d =>
        {
            var v1 = d.Tracks.Single(t => t.Kind == MediaKind.Video && t.Order == 0);
            var a1 = d.Tracks.Single(t => t.Kind == MediaKind.Audio && t.Order == 0);
            var v2 = d.AddTrack(MediaKind.Video);
            return new[] { d.Insert(new MediaAsset("v.mp4", "main.mp4", MediaKind.Video, 4000, false), v1.Id, 1200),
                d.Insert(new MediaAsset("o.mp4", "overlay.mp4", MediaKind.Video, 4000, false), v2.Id, 2200),
                d.Insert(new MediaAsset("a.wav", "speech.wav", MediaKind.Audio, 4000, true), a1.Id, 3200) };
        }).AsTask();
        Harness.Wait(create);
        foreach (var clip in create.Result) source.Project.AttachClip(0, 15, clip.Id, clip.Asset.Name);
        source.Project.AttachClip(35, 16, create.Result[0].Id, create.Result[0].Asset.Name);
        Harness.Wait(source.DisposeAsync().AsTask());
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1280, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            var view = script.TextArea.TextView;
            var origin = view.TranslatePoint(new Point(18, 8), window)!.Value;
            script.CaretOffset = script.Text.Length; Harness.Pump();
            window.MouseMove(origin);
            Harness.RunFor(500);
            var strip = editor.GetLogicalDescendants().OfType<Border>().Single(x => AutomationProperties.GetName(x) == "Script links");
            Harness.Check(!strip.IsVisible, "Hover must not reveal links.");
            script.CaretOffset = 5; Harness.Pump();
            Harness.Check(strip.IsVisible, "The caret inside linked text must reveal links.");
            var stripBottom = strip.TranslatePoint(new Point(0, strip.Bounds.Height), window)!.Value.Y;
            var textTop = view.TranslatePoint(new Point(0, 0), window)!.Value.Y;
            Harness.Check(stripBottom <= textTop, "Links must never overlap script text.");
            var buttons = strip.GetVisualDescendants().OfType<Button>().Where(b => (AutomationProperties.GetName(b) ?? "").StartsWith("Linked to script ")).ToArray();
            Harness.Check(buttons.Length == 3 && buttons.Select(b => AutomationProperties.GetName(b)).SequenceEqual(new[] { "Linked to script main.mp4", "Linked to script overlay.mp4", "Linked to script speech.wav" }), "Links must be ordered V1, V2, A1.");
            window.MouseDown(origin, MouseButton.Left); window.MouseUp(origin, MouseButton.Left); Harness.Pump();
            Harness.Check(script.SelectionLength == 0 && strip.IsVisible, "A click in linked text must show the strip.");
            var stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(stateTask);
            var state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("positionMs").GetInt64() == 0, "Clicking text must not seek a clip.");
            window.MouseMove(origin + new Vector(2, 0)); Harness.RunFor(500);
            buttons = strip.GetVisualDescendants().OfType<Button>().Where(b => (AutomationProperties.GetName(b) ?? "").StartsWith("Linked to script ")).ToArray();
            Click(window, buttons[1]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("positionMs").GetInt64() == 2200 && state.GetProperty("workspace").GetString() == "Script", "Chip must seek its exact clip and stay in Script.");
            var remove = strip.GetVisualDescendants().OfType<Button>().Single(b => (AutomationProperties.GetName(b) ?? "").EndsWith("overlay.mp4") && (AutomationProperties.GetName(b) ?? "").StartsWith("Unlink"));
            Click(window, remove);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 3, "Unlink must remove only its own relation.");
            var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
            void Pick(TimelineClip clip)
            {
                var index = surface.Rows.ToList().FindIndex(t => t.Id == surface.Document.TrackFor(clip));
                ClickAt(window, surface, new Point((clip.StartMs + 400) * surface.PixelsPerMs,
                    TimelineSurface.RulerHeight + index * TimelineSurface.TrackHeight + 10));
            }
            script.Select(6, 9); Harness.Pump();
            Pick(create.Result[0]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 3, "Clicking a clip after selecting text must not create a link.");
            Pick(create.Result[2]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 3, "Ordinary timeline navigation must not create a link.");
            script.Select(0, 0); script.Select(6, 9); Harness.Pump();
            Pick(create.Result[2]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 3, "Reselecting text must not enable automatic linking.");
            script.CaretOffset = script.Text.Length; Harness.Pump();
            Harness.Check(!strip.IsVisible, "The strip must collapse outside linked text.");
            var mode = editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Live Preview");
            Click(window, mode); Harness.Pump();
            Harness.Check(script.Text.Contains("<!--a:"), "Source must display explicit link markers.");
            var plainWord = script.Text.IndexOf("First", StringComparison.Ordinal);
            script.Document.Insert(plainWord + 5, " edited"); Harness.Pump();
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("script").GetString()!.Contains("First edited paragraph"), "Source edits must update plain script.");
            Harness.Check(!state.GetProperty("script").GetString()!.Contains("animastory:"), "Source markers must stay out of spoken script.");
            var close = script.Text.IndexOf("<!--/a:", StringComparison.Ordinal);
            var end = script.Text.IndexOf("-->", close, StringComparison.Ordinal) + 3;
            script.Document.Remove(close, end - close); Harness.Pump();
            Harness.Check(File.Exists(Path.Combine(path, "script-source-draft.md")), "Incomplete markers must be saved as a recovery draft.");
            mode = editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Source");
            Click(window, mode); Harness.Pump();
            Harness.Check(AutomationProperties.GetName(mode) == "Source", "An incomplete draft must not be discarded by changing view.");


        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        var reopened = new EditorView(new FakeBackend());
        var reopenedWindow = Harness.Show(reopened, 1280, 800);
        try
        {
            Harness.Wait(reopened.OpenFromProjectsAsync(id));
            reopened.DesktopShowSection("Script"); Harness.Pump();
            var recovered = reopened.GetVisualDescendants().OfType<TextEditor>().Single();
            Harness.Check(recovered.Text.Contains("<!--a:") && !ScriptLinksMarkdown.Read(recovered.Text).Valid,
                "An unfinished marker draft must be recovered after reopen.");
        }
        finally { Harness.Wait(reopened.CloseProjectAsync()); reopenedWindow.Close(); }
    }
    public static void ScriptDraftCollaboration() => CheckScriptDraftCollaboration(failPersistence: false);
    public static void ScriptDraftPersistenceFailure() => CheckScriptDraftCollaboration(failPersistence: true);

    private static void CheckScriptDraftCollaboration(bool failPersistence)
    {
        var id = "script-draft-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var opening = ProjectConnection.OpenLocalAsync(id, path); Harness.Wait(opening);
        opening.Result.Project.Append("First paragraph.");
        opening.Result.Project.AttachClip(0, 5, Guid.NewGuid(), "first.mp4");
        Harness.Wait(opening.Result.DisposeAsync().AsTask());
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1280, 800);
        ProjectConnection? remote = null;
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script"); Harness.Pump();
            var local = (ProjectConnection)typeof(EditorView).GetField("connection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;
            var remoteOpening = ProjectConnection.OpenLocalAsync(id, Path.Combine(Harness.Directory, "remote-" + id)); Harness.Wait(remoteOpening);
            remote = remoteOpening.Result;
            remote.Shared.Crdt.ApplyUpdate(local.Shared.Crdt.EncodeStateAsUpdate());
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            var mode = editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Live Preview");
            Click(window, mode); Harness.Pump();
            var close = script.Text.IndexOf("<!--/a:", StringComparison.Ordinal);
            var end = script.Text.IndexOf("-->", close, StringComparison.Ordinal) + 3;
            var removed = script.Text[close..end];
            if (failPersistence) Directory.CreateDirectory(Path.Combine(path, "script-source-draft-base.json"));
            script.Document.Remove(close, end - close); Harness.Pump();
            var narration = editor.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Narrate selected text");
            Harness.Check(!narration.IsEnabled, "Narration must be unavailable during an incomplete source draft.");
            if (failPersistence)
            {
                var original = local.Project.Script;
                script.Document.Insert(script.Text.IndexOf("paragraph", StringComparison.Ordinal), "local ");
                script.Document.Insert(close, removed); Harness.Pump();
                Harness.Check(local.Project.Script == original, "An unpersisted draft must remain a conflict after repair.");
                script.Document.Remove(close, removed.Length); Harness.Pump();
            }
            remote.Project.Append(" Remote text.");
            remote.Project.AttachClip(6, 9, Guid.NewGuid(), "remote.mp4");
            local.Shared.Crdt.ApplyUpdate(remote.Shared.Crdt.EncodeStateAsUpdate()); Harness.Pump();
            script.Document.Insert(close, removed); Harness.Pump();
            Harness.Check(local.Project.Script == "First paragraph. Remote text.", "Repairing stale draft must not overwrite remote text.");
            Harness.Check(local.Project.Clips().Count == 2, "Repairing stale draft must not remove remote links.");
            if (!failPersistence)
                Harness.Check(File.Exists(Path.Combine(path, "script-source-draft.md")), "Conflicted draft must remain available.");
            else
                Harness.Check(script.Text.Contains("local paragraph"), "Failed draft persistence must not let a remote refresh overwrite the editor.");
            typeof(EditorView).GetMethod("DiscardScriptDraft", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(editor, null);
            Harness.Pump();
            Harness.Check(script.Text.Contains("Remote text.") && script.Text.Contains("remote.mp4"), "Discard must reload the remote script and links.");
        }
        finally
        {
            if (remote is not null) Harness.Wait(remote.DisposeAsync().AsTask());
            Harness.Wait(editor.CloseProjectAsync()); window.Close();
        }
    }

}
