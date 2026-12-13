using Animastory;
using Avalonia.Controls;

internal static partial class Scenarios
{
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
    public IMediaTransport CreateTransport(bool video) => video ? Video = new RecordingSeekTransport() : new RecordingSeekTransport();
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
    public void Open(string path, long positionMs, bool playing) { Opens++; LastOpenPosition = positionMs; Playing = playing; }
    public void Seek(long positionMs) { Seeks++; LastSeek = positionMs; }
    public void SetPlaying(bool playing) => Playing = playing;
    public void Clear() => Clears++;
    public void Dispose() { }
}
