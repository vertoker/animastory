using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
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
            window.MouseMove(origin);
            Harness.RunFor(500);
            var strip = editor.GetVisualDescendants().OfType<Border>().Single(x => AutomationProperties.GetName(x) == "Script links");
            Harness.Check(strip.IsVisible, "Hover must reveal links after a delay.");
            var stripBottom = strip.TranslatePoint(new Point(0, strip.Bounds.Height), window)!.Value.Y;
            var textTop = view.TranslatePoint(new Point(0, 0), window)!.Value.Y;
            Harness.Check(stripBottom <= textTop, "Links must never overlap script text.");
            var buttons = strip.GetVisualDescendants().OfType<Button>().Where(b => (AutomationProperties.GetName(b) ?? "").StartsWith("Linked to script ")).ToArray();
            Harness.Check(buttons.Length == 3 && buttons.Select(b => AutomationProperties.GetName(b)).SequenceEqual(new[] { "Linked to script main.mp4", "Linked to script overlay.mp4", "Linked to script speech.wav" }), "Links must be ordered V1, V2, A1.");
            window.MouseDown(origin, MouseButton.Left); window.MouseUp(origin, MouseButton.Left); Harness.Pump();
            Harness.Check(script.SelectionLength == 0 && !strip.IsVisible, "A text click must place the caret and hide the strip.");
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
            Harness.Check(state.GetProperty("links").GetArrayLength() == 4, "Clicking a clip after selecting text must create a link.");
            Pick(create.Result[2]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 4, "Ordinary timeline navigation must not create another link.");
            script.Select(0, 0); script.Select(6, 9); Harness.Pump();
            Pick(create.Result[2]);
            stateTask = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None); Harness.Wait(stateTask);
            state = System.Text.Json.JsonSerializer.SerializeToElement(stateTask.Result);
            Harness.Check(state.GetProperty("links").GetArrayLength() == 5, "Reselecting text must allow linking another clip.");

        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }
}
