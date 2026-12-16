using System.Reflection;
using Animastory;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

internal static partial class Scenarios
{
    private sealed class CompositeBackend : IMediaBackend
    {
        public readonly List<CompositeTransport> Videos = [];
        public bool SupportsVideoComposition => true;
        public IMediaTransport CreateTransport(bool video)
        {
            if (!video) return new FakeTransport();
            var transport = new CompositeTransport();
            Videos.Add(transport);
            return transport;
        }
        public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
        public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) =>
            Task.FromResult(new MediaPreview([new Bitmap(path)], []));
    }

    private sealed class CompositeTransport : IMediaTransport
    {
        public readonly VlcVideoSurface Video = new(720);
        public Control Surface => Video;
        public long? PlaybackPositionMs => null;
        public event Action<string>? Failed { add { } remove { } }
        public void Open(string path, long positionMs, bool playing) => Video.FreezeFrames();
        public void Seek(long positionMs) => Video.FreezeFrames();
        public void SetPlaying(bool playing) { if (playing) Video.ResumeFrames(); }
        public void Clear() => Video.Clear();
        public void Dispose() => Video.DisposeFrames();
    }

    public static void CoherentVideoLayers()
    {
        var open = ProjectConnection.OpenLocalAsync("layerframes", Path.Combine(Harness.Directory, "layerframes"));
        Harness.Wait(open);
        var workspace = open.Result.Timeline!;
        var first = new MediaAsset("first", "first.mp4", MediaKind.Video, 4000, false);
        var second = first with { FileName = "second" };
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(first))!);
        foreach (var asset in new[] { first, second }) File.WriteAllBytes(workspace.AssetPath(asset), png);
        Harness.Wait(workspace.EditAsync(doc =>
        {
            doc.Append(first);
            doc.Insert(second, doc.AddTrack(MediaKind.Video).Id, 0);
            doc.Append(first);
            return true;
        }).AsTask());
        var backend = new CompositeBackend();
        var timeline = new TimelineEditor(backend, true);
        var window = Harness.Show(timeline.Preview, 390, 370);
        try
        {
            timeline.SetWorkspace(workspace);
            timeline.SetVisible(true);
            Harness.Check(backend.Videos.Count == 2, "Expected two video lanes.");
            var a = backend.Videos[0].Video;
            var b = backend.Videos[1].Video;
            Bitmap Frame() => new(new MemoryStream(png));
            Bitmap? Shown(VlcVideoSurface surface) => (Bitmap?)typeof(VlcVideoSurface).GetField("exactStill", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface);
            var oldA = Frame(); var oldB = Frame();
            a.SetStill(oldA); b.SetStill(oldB);
            Harness.Check(Shown(a) == oldA && Shown(b) == oldB, "Initial composition should publish together.");
            timeline.Seek(1000);
            var stale = Frame(); a.SetStill(stale, false);
            Harness.Check(Shown(a) == oldA && Shown(b) == oldB, "Stale frames must not replace the composition.");
            var newA = Frame(); a.SetStill(newA);
            Harness.Check(Shown(a) == oldA && Shown(b) == oldB, "One completed lane must not publish early.");
            timeline.Seek(2000);
            a.SetStill(Frame(), false);
            var finalB = Frame(); b.SetStill(finalB);
            Harness.Check(Shown(a) == oldA && Shown(b) == oldB, "Superseded staged frames must not publish.");
            var finalA = Frame(); a.SetStill(finalA);
            Harness.Check(Shown(a) == finalA && Shown(b) == finalB, "Current lane frames should publish together.");
            timeline.Seek(4500);
            Harness.Check(Shown(a) == finalA && Shown(b) == finalB && b.IsVisible, "A disappearing lane must remain until the other lane is ready.");
            var boundary = Frame(); a.SetStill(boundary);
            Harness.Check(Shown(a) == boundary && Shown(b) is null && !b.IsVisible, "Boundary publishes the frame and removes the old lane together.");
        }
        finally { timeline.Dispose(); window.Close(); }
    }
}
