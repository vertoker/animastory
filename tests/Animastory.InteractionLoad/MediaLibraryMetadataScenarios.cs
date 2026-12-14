using Animastory;
using Avalonia.Controls;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void MediaLibrarySelectedMetadata()
    {
        var root = Path.Combine(Harness.Directory, "library-metadata");
        var open = ProjectConnection.OpenLocalAsync("library-metadata", root); Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var audio = new MediaAsset("audio", "audio.wav", MediaKind.Audio, 2000, true);
        var video = new MediaAsset("video", "video.mp4", MediaKind.Video, 4000, true);
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(audio))!);
        File.WriteAllBytes(workspace.AssetPath(audio), [1]); File.WriteAllBytes(workspace.AssetPath(video), [1]);
        var create = workspace.EditAsync(doc => { doc.Append(audio); doc.Append(video); return true; }).AsTask(); Harness.Wait(create);
        var backend = new MetadataTestBackend();
        var editor = new TimelineEditor(backend, false);
        var window = Harness.Show(editor.Library, 600, 500);
        try
        {
            editor.SetWorkspace(workspace); window.UpdateLayout(); Harness.Pump();
            var list = editor.Library.GetVisualDescendants().OfType<ListBox>().Single();
            var height = list.Bounds.Height;
            Harness.Check(backend.Requests.Count == 0, "Opening the media library must not probe unselected sources.");
            list.SelectedIndex = 1;
            WaitUntil(() => backend.Requests.Count == 1);
            var first = backend.Requests[0];
            list.SelectedIndex = 0;
            WaitUntil(() => backend.Requests.Count == 2 && first.Token.IsCancellationRequested);
            backend.Requests[1].Complete(new MediaSourceMetadata(Codec: "pcm_s16le", SampleRate: 48000, Channels: 2));
            WaitUntil(() => editor.Library.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("48 kHz") == true));
            Harness.Check(editor.Library.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("PCM_S16LE") == true && x.Text.Contains("2 ch")), "Audio metadata must include codec and channels.");
            list.SelectedIndex = 1; WaitUntil(() => backend.Requests.Count == 3);
            backend.Requests[2].Complete(new MediaSourceMetadata(1920, 1080, 29.97, "h264"));
            WaitUntil(() => editor.Library.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("1920 × 1080") == true));
            var details = editor.Library.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text?.Contains("1920 × 1080") == true);
            Harness.Check(details.Text!.Contains("29,97 fps") || details.Text.Contains("29.97 fps"), "Video frame rate is missing.");
            Harness.Check(details.Text.Contains("H264") && details.Text.Contains("✓"), "Video codec or audio presence is missing.");
            list.SelectedIndex = 0; list.SelectedIndex = 1; Harness.Pump();
            Harness.Check(backend.Requests.Count == 3, "Reselecting a source must use cached metadata.");
            window.UpdateLayout();
            Harness.Check(Math.Abs(list.Bounds.Height - height) < 0.1, "Metadata must not resize the media grid.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
    }
    public static void DesktopSourceMetadata()
    {
        var videoPath = Path.Combine(Harness.Directory, "metadata-video.mp4");
        var audioPath = Path.Combine(Harness.Directory, "metadata-audio.wav");
        var imagePath = Path.Combine(Harness.Directory, "metadata-image.png");
        RunFfmpeg(["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=1",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", videoPath]);
        RunFfmpeg(["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=1",
            "-ac", "2", "-c:a", "pcm_s16le", audioPath]);
        File.WriteAllBytes(imagePath, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC"));
        using var backend = new DesktopMediaBackend();
        var video = backend.ReadSourceMetadataAsync(videoPath, new MediaAsset("video", "video.mp4", MediaKind.Video, 1000, false), CancellationToken.None);
        var audio = backend.ReadSourceMetadataAsync(audioPath, new MediaAsset("audio", "audio.wav", MediaKind.Audio, 1000, true), CancellationToken.None);
        var image = backend.ReadSourceMetadataAsync(imagePath, new MediaAsset("image", "image.png", MediaKind.Video, 5000, false, IsStill: true), CancellationToken.None);
        Harness.Wait(Task.WhenAll(video, audio, image));
        var thumbnail = backend.ReadThumbnailAsync(videoPath, 720, CancellationToken.None);
        Harness.Wait(thumbnail);
        using var frame = thumbnail.Result;
        Harness.Check(frame is { PixelSize.Width: 288, PixelSize.Height: 162 },
            "Source scrubbing must return an actual downscaled frame and retain aspect ratio.");
        Harness.Check(video.Result is { Width: 320, Height: 180, FramesPerSecond: 25, Codec: "h264" }, "ffprobe must report video dimensions, rate and codec.");
        Harness.Check(audio.Result is { SampleRate: 48000, Channels: 2, Codec: "pcm_s16le" }, "ffprobe must report audio sample rate, channels and codec.");
        Harness.Check(image.Result is { Width: 16, Height: 9, FramesPerSecond: null }, "ffprobe must report the original image size without a video frame rate.");
    }

}

internal sealed class MetadataTestBackend : IMediaBackend, IMediaSourceMetadataBackend
{
    public sealed record Request(CancellationToken Token, TaskCompletionSource<MediaSourceMetadata> Result)
    {
        public void Complete(MediaSourceMetadata value) => Result.TrySetResult(value);
    }
    public List<Request> Requests { get; } = [];
    public IMediaTransport CreateTransport(bool video) => new FakeTransport();
    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
    public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) => Task.FromResult(new MediaPreview([], []));
    public Task<MediaSourceMetadata> ReadSourceMetadataAsync(string path, MediaAsset asset, CancellationToken cancellation)
    {
        var result = new TaskCompletionSource<MediaSourceMetadata>(TaskCreationOptions.RunContinuationsAsynchronously);
        Requests.Add(new Request(cancellation, result));
        return result.Task.WaitAsync(cancellation);
    }
}
