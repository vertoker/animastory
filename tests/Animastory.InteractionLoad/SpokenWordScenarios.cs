using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void SpokenWordCursor()
    {
        const string id = "spoken-word-follow";
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var opening = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(opening);
        var source = opening.Result;
        var before = string.Concat(Enumerable.Repeat("Keep reading here.\n\n", 40));
        const string spoken = "**Квадра́т** и корень";
        source.Project.Append(before + spoken);
        var asset = new MediaAsset("test.wav", "test.wav", MediaKind.Audio, 30000, true);
        var workspace = source.Timeline!;
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(asset))!);
        File.WriteAllBytes(workspace.AssetPath(asset), [1, 2]);
        var edit = workspace.EditAsync(doc => doc.Append(asset)).AsTask();
        Harness.Wait(edit);
        source.Project.AttachClip(before.Length, spoken.Length, edit.Result.Id, asset.Name);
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
            script.Select(0, 4);
            var point = view.TranslatePoint(new Point(120, 100), window)!.Value;
            void Toggle(string name) { Click(window, VisibleButton(editor, name)); Harness.RunFor(200); }
            Toggle("Play");
            Harness.Check(editor.CurrentWord is { } word && script.Document.GetText(word) == "Квадра́т" &&
                view.VerticalOffset > 500, "Play must reveal the spoken word, excluding Markdown.");
            Harness.Check(script.SelectedText == "Keep", "The speech marker cannot take over the editing selection.");
            window.MouseWheel(point, new Vector(0, 30));
            Harness.RunFor(250);
            var away = view.VerticalOffset;
            Harness.Check(away < 500, "Reading elsewhere must override tracking.");
            Toggle("Pause");
            Harness.Check(view.VerticalOffset == away && editor.CurrentWord is null, "Pause cannot scroll the script.");
            Toggle("Play");
            Harness.Check(view.VerticalOffset > 500, "Play must return to the spoken word.");
            window.MouseWheel(point, new Vector(0, 30));
            Harness.RunFor(TimelineEditor.ManualScrollDelay + 400);
            Harness.Check(view.VerticalOffset > 500, "The script should follow after an idle period.");
            Toggle("Follow spoken words");
            Harness.Check(editor.CurrentWord is null && !AppSettings.Load().SpeechCursor,
                "The cursor should turn off immediately and save the choice.");
            Toggle("Follow spoken words");
            Harness.Check(editor.CurrentWord is not null, "The cursor should come back without restarting playback.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }
}
