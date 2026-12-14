using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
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
            Harness.Check(pasted.StartMs == 7000 && pasted.InMs == 1000 && pasted.Visual.Opacity == .5,
                "Paste must find a non-overlapping interval and preserve the copied clip.");
        }
        finally { editor.Dispose(); window.Close(); }
    }
}
