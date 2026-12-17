using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Automation;

internal static partial class Scenarios
{
    public static void ClipAudioCanBeMutedDuringPlayback()
    {
        const string project = "clip-audio";
        var open = ProjectConnection.OpenLocalAsync(project, Path.Combine(AppData.Root, "workspaces", project));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var video = new MediaAsset("clip.mp4", "Clip with sound", MediaKind.Video, 6000, true);
        var audio = new MediaAsset("voice.wav", "Narration", MediaKind.Audio, 6000, true);
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(video))!);
        File.WriteAllBytes(workspace.AssetPath(video), [1]);
        File.WriteAllBytes(workspace.AssetPath(audio), [2]);
        var create = workspace.EditAsync(doc =>
        {
            var clip = doc.Append(video);
            doc.Split(clip.Id, 3000);
            doc.Append(audio);
            return clip.Id;
        }).AsTask();
        Harness.Wait(create);
        Harness.Wait(open.Result.DisposeAsync().AsTask());

        var backend = new RecordingSeekBackend();
        var editor = new EditorView(backend);
        var window = Harness.Show(editor, 1180, 780);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(project));
            editor.DesktopShowSection("Video");
            Harness.Pump();
            var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
            ClickAt(window, surface, new Point(80, TimelineSurface.RulerHeight + 11));
            Click(window, Visible("Inspector"));
            Harness.Wait(editor.RunAutomationAsync(new EditorCommand("playback", Project: project, Playing: true), CancellationToken.None));
            var originalVideo = backend.Video!;
            var narration = backend.Audio!;
            var opens = originalVideo.Opens;
            Click(window, Visible("Mute clip audio"));
            WaitUntil(() => surface.Document.FindClip(create.Result)?.AudioMuted == true && originalVideo.Muted);
            Harness.Check(originalVideo.Playing && originalVideo.Opens == opens && narration.Playing && !narration.Muted,
                "Muting a clip must continue playback and preserve the picture and separate narration.");
            Harness.Check(Visible("Unmute clip audio").IsEnabled, "The inspector must show that sound can be restored.");

            Seek(4200);
            Harness.Check(!originalVideo.Muted && originalVideo.Opens == opens, "Another clip of the same file must keep its sound.");
            editor.DesktopUndo();
            WaitUntil(() => surface.Document.FindClip(create.Result)?.AudioMuted == false);
            editor.DesktopRedo();
            WaitUntil(() => surface.Document.FindClip(create.Result)?.AudioMuted == true);
            Seek(1000);
            Harness.Check(originalVideo.Muted && !narration.Muted, "Redo must restore mute for only the original clip.");

            Button Visible(string name) => editor.GetVisualDescendants().OfType<Button>()
                .Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
            void Seek(long time) => Harness.Wait(editor.RunAutomationAsync(new EditorCommand("seek", Project: project, TimeMs: time), CancellationToken.None));
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void TrackOutputControls()
    {
        var open = ProjectConnection.OpenLocalAsync("outputs", Path.Combine(Harness.Directory, "outputs"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var video = new MediaAsset("clip.mp4", "Video", MediaKind.Video, 30000, false);
        var audio = new MediaAsset("sound.wav", "Sound", MediaKind.Audio, 30000, true);
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(video))!);
        File.WriteAllBytes(workspace.AssetPath(video), [1]);
        File.WriteAllBytes(workspace.AssetPath(audio), [2]);
        Harness.Wait(workspace.EditAsync(doc => { doc.Append(video); return doc.Append(audio); }).AsTask());
        var backend = new RecordingSeekBackend();
        var editor = new TimelineEditor(backend, false);
        var window = Harness.Show(editor.Tracks, 960, 440);
        try
        {
            editor.SetWorkspace(workspace);
            editor.Seek(2000);
            editor.SetPlayback(true);
            void Toggle(string name)
            {
                window.UpdateLayout(); Harness.Pump();
                Click(window, editor.Tracks.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetName(b) == name));
                Harness.RunFor(80);
            }
            Toggle("Mute track A1");
            Harness.Check(backend.Audio?.Clears == 1 && backend.Video!.Surface!.IsVisible, "Mute must silence only A1.");
            Toggle("Hide track V1");
            Harness.Check(!backend.Video!.Surface!.IsVisible && editor.IsPlaying, "Hide must not pause playback.");
            Toggle("Unmute track A1");
            Toggle("Show track V1");
            Harness.Check(backend.Audio!.LastOpenPosition >= 2000 && backend.Video.LastOpenPosition >= 2000 &&
                backend.Video.Surface.IsVisible, "Both tracks must rejoin at the current playhead.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(open.Result.DisposeAsync().AsTask()); }
    }

    public static void PlaybackSeekReuse()
    {
        var path = Path.Combine(Harness.Directory, "seek-reuse");
        var open = ProjectConnection.OpenLocalAsync("seek-reuse", path); Harness.Wait(open);
        var project = open.Result;
        var workspace = project.Timeline!;
        var first = new MediaAsset("one.mp4", "One", MediaKind.Video, 3000, false);
        var second = new MediaAsset("two.mp4", "Two", MediaKind.Video, 3000, false);
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(first))!);
        File.WriteAllBytes(workspace.AssetPath(first), [1]);
        File.WriteAllBytes(workspace.AssetPath(second), [2]);
        var setup = workspace.EditAsync(doc =>
        {
            var track = doc.Tracks.Single(x => x.Kind == MediaKind.Video).Id;
            var start = doc.Insert(first, track, 0);
            doc.Split(start.Id, 1500);
            doc.Insert(first, track, 3000);
            doc.Insert(first, track, 6000);
            doc.Insert(second, track, 9000);
            return true;
        }).AsTask();
        Harness.Wait(setup);
        var backend = new RecordingSeekBackend();
        var editor = new TimelineEditor(backend, false);
        var window = Harness.Show(editor.Tracks, 1000, 400);
        try
        {
            editor.SetWorkspace(workspace); editor.SetVisible(true); Harness.Pump();
            editor.Seek(200); Harness.Pump();
            var transport = backend.Video ?? throw new InvalidOperationException("Video transport missing.");
            var opens = transport.Opens;
            editor.Seek(1800); Harness.Pump();
            Harness.Check(transport.Opens == opens && transport.LastSeek == 1800, "A split must seek within the existing source, including its nonzero in-point.");
            editor.Seek(3500); Harness.Pump();
            Harness.Check(transport.Opens == opens && transport.LastSeek == 500, "A second clip of the same file must reuse the decoder with its own offset.");
            editor.SetPlayback(true); editor.Seek(6500); Harness.Pump();
            Harness.Check(transport.Opens == opens && transport.LastSeek == 500 && transport.Playing, "Playing seeks must retain the decoder and playback state.");
            var beforePauseSeeks = transport.Seeks;
            editor.SetPlayback(false);
            Harness.Check(!transport.Playing && transport.Seeks == beforePauseSeeks + 1 && transport.LastSeek == 500,
                "Manual pause must request the current source frame once.");
            editor.SetPlayback(false);
            Harness.Check(transport.Seeks == beforePauseSeeks + 1, "Repeated pause must not request the frame again.");
            editor.Seek(9500); Harness.Pump();
            Harness.Check(transport.Opens == opens + 1 && !transport.Playing && transport.LastOpenPosition == 500, "Changing file must open the new file at the requested offset and preserve pause.");
            editor.Seek(3500); Harness.Pump();
            Harness.Check(transport.Opens == opens + 2 && transport.LastOpenPosition == 500, "Returning to a previous file must reopen it.");
            File.Delete(workspace.AssetPath(first));
            editor.Seek(6500); Harness.Pump();
            Harness.Check(transport.Clears > 0, "A missing asset must clear the old decoder instead of reusing it.");
            File.WriteAllBytes(workspace.AssetPath(first), [1]);
            editor.Seek(3500); Harness.Pump();
            Harness.Check(transport.Opens == opens + 3 && transport.LastOpenPosition == 500, "A newly available file must be opened instead of reusing a cleared decoder.");
        }
        finally { editor.Dispose(); window.Close(); Harness.Wait(project.DisposeAsync().AsTask()); }
    }
}

internal sealed class RecordingSeekBackend : IMediaBackend
{
    public bool SupportsVideoComposition => true;
    public RecordingSeekTransport? Video { get; private set; }
    public RecordingSeekTransport? Audio { get; private set; }
    public IMediaTransport CreateTransport(bool video) => video ? Video = new RecordingSeekTransport() : Audio = new RecordingSeekTransport();
    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
    public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) => throw new NotSupportedException();
}

internal sealed class RecordingSeekTransport : IMediaTransport
{
    public Control? Surface { get; } = new Border();
    public long? PlaybackPositionMs => null;
    public event Action<string>? Failed { add { } remove { } }
    public int Opens { get; private set; }
    public int Clears { get; private set; }
    public int Seeks { get; private set; }
    public long LastSeek { get; private set; } = -1;
    public long LastOpenPosition { get; private set; } = -1;
    public bool Playing { get; private set; }
    public bool Muted { get; private set; }
    public void Open(string path, long positionMs, bool playing) { Opens++; LastOpenPosition = positionMs; Playing = playing; }
    public void Seek(long positionMs) { Seeks++; LastSeek = positionMs; }
    public void SetPlaying(bool playing) => Playing = playing;
    public void SetMuted(bool muted) => Muted = muted;
    public void Clear() => Clears++;
    public void Dispose() { }
}
