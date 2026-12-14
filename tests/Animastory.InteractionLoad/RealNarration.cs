using System.Diagnostics;
using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using LibVLCSharp.Shared;

internal static partial class Scenarios
{
    // Explicit invocation only. Uses the locally installed voice and actual desktop backend.
    private static void RealNarration()
    {
        Core.Initialize(Environment.GetEnvironmentVariable("ANIMASTORY_VLC_DIR")
            ?? throw new InvalidOperationException("Set ANIMASTORY_VLC_DIR to the desktop VLC directory."));
        const string id = "lesson-voice";
        const string passage = "За́мок… замо́к.";
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var create = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(create);
        create.Result.Project.Append("Before " + passage + " After.");
        Harness.Wait(create.Result.DisposeAsync().AsTask());
        using var backend = new DesktopMediaBackend();
        var editor = new EditorView(backend);
        var window = Harness.Show(editor, 1240, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            script.Select(7, passage.Length);
            Harness.Pump();
            var button = editor.GetVisualDescendants().OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == "Narrate selected text");
            var initial = button.TranslatePoint(default, window);
            ClickAt(window, button, new Point(14, 14));
            Harness.Check(!button.IsEnabled, "The button must prevent duplicate jobs during synthesis.");
            var start = Stopwatch.StartNew();
            while (!button.IsEnabled && start.Elapsed < TimeSpan.FromSeconds(25)) Harness.RunFor(25);
            Harness.Check(button.IsEnabled && button.TranslatePoint(default, window) == initial,
                "The voice button must return to the same position.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        var reopen = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(reopen);
        var lesson = reopen.Result;
        try
        {
            var link = lesson.Project.Clips().Single();
            var clip = lesson.Timeline!.Snapshot().Clips.Single();
            Harness.Check(link.Quote == passage && link.TimelineClipId == clip.Id, "The selection must anchor the new clip.");
            Harness.Check(clip.Asset.Kind == MediaKind.Audio && clip.LengthMs > 500 && lesson.Timeline.HasAsset(clip.Asset),
                "The generated WAV must persist in the project.");
            if (Environment.GetEnvironmentVariable("ANIMASTORY_REQUIRE_ALIGNMENT") == "1")
            {
                var timing = NarrationTiming.ReadAsync(clip.Asset.Sha256!);
                Harness.Wait(timing);
                Harness.Check(timing.Result is { Starts.Length: 2 } marks && marks.Starts[1] > 400,
                    "The local aligner should recognize both words separated by the pause.");
            }
        }
        finally { Harness.Wait(lesson.DisposeAsync().AsTask()); }
    }
}
