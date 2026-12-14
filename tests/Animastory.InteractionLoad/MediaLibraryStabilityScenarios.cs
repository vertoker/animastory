using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Media.Imaging;

internal static partial class Scenarios
{
    public static void MediaLibraryPreviewStability()
    {
        var root = Path.Combine(Harness.Directory, "library-stability");
        var open = ProjectConnection.OpenLocalAsync("library-stability", root); Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        
        var assets = Enumerable.Range(0, 40).Select(i => new MediaAsset($"audio-{i:D2}", $"audio-{i:D2}.wav", MediaKind.Audio, 1000, true)).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(assets[0]))!);
        foreach (var asset in assets) File.WriteAllBytes(workspace.AssetPath(asset), new byte[1024]);
        var picture = new MediaAsset("picture", "picture.png", MediaKind.Video, 5000, false, IsStill: true);
        var create = workspace.EditAsync(doc => { foreach (var asset in assets) doc.Append(asset); doc.Append(picture); return true; }).AsTask(); Harness.Wait(create);
        var backend = new DeferredPreviewBackend();
        var editor = new TimelineEditor(backend, false);
        var window = Harness.Show(editor.Library, 800, 600);
        try
        {
            editor.SetWorkspace(workspace); window.UpdateLayout(); Harness.Pump();
            var list = editor.Library.GetVisualDescendants().OfType<ListBox>().Single();
            Harness.Check(list.ItemCount == 41, "Expected forty-one library items.");
            var initialSource = list.ItemsSource;
            var initialHeight = list.Bounds.Height;
            list.SelectedIndex = 40; window.UpdateLayout(); Harness.Pump();
            Harness.Check(editor.Library.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("picture.png · PNG") == true), "Still images must be labelled PNG.");
            list.SelectedIndex = 0; window.UpdateLayout(); Harness.Pump();
            Harness.Check(Math.Abs(list.Bounds.Height - initialHeight) < 0.1, "Selecting an item must not resize the grid.");
            Harness.Check(editor.Library.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("MiB") == true), "Selected metadata must contain file size.");
            backend.Release();
            WaitUntil(() => backend.Completed == 40);
            window.UpdateLayout(); Harness.Pump();
            Harness.Check(ReferenceEquals(initialSource, list.ItemsSource), "Preview completion must not replace the list source.");
            Harness.Check(list.SelectedIndex == 0 && Math.Abs(list.Bounds.Height - initialHeight) < 0.1, "Preview completion must retain selection and geometry.");
            Harness.Check(editor.Library.GetVisualDescendants().Any(v => v.GetType().Name == "LibraryWaveform" &&
                v.GetType().GetField("peaks", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(v) is float[] { Length: > 0 }),
                "Audio cards must display loaded peak data.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
    }
    public static void MediaLibraryHoverMarker()
    {
        var root = Path.Combine(Harness.Directory, "library-hover");
        var open = ProjectConnection.OpenLocalAsync("library-hover", root); Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var asset = new MediaAsset("video", "video.mp4", MediaKind.Video, 4000, false);
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.AssetPath(asset))!);
        File.WriteAllBytes(workspace.AssetPath(asset), [1]);
        var create = workspace.EditAsync(doc => doc.Append(asset)).AsTask(); Harness.Wait(create);
        var backend = new DeferredPreviewBackend(); backend.Release();
        var editor = new TimelineEditor(backend, false);
        var window = Harness.Show(editor.Library, 600, 500);
        try
        {
            editor.SetWorkspace(workspace);
            WaitUntil(() => backend.Completed == 1);
            window.UpdateLayout(); Harness.Pump();
            var thumb = editor.Library.GetVisualDescendants().OfType<Grid>()
                .Single(x => AutomationProperties.GetName(x) == "Media thumbnail");
            var marker = editor.Library.GetVisualDescendants().OfType<Border>()
                .Single(x => AutomationProperties.GetName(x) == "Video hover position");
            var point = thumb.TranslatePoint(new Point(thumb.Bounds.Width * 0.75, thumb.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point); Harness.Pump();
            Harness.Check(marker.IsVisible && marker.Margin.Left > thumb.Bounds.Width / 2, "Hover must show the source position.");
            window.MouseMove(point - new Vector(29, 0));
            window.MouseMove(point - new Vector(62, 0));
            window.MouseMove(point);
            Harness.RunFor(280);
            Harness.Check(backend.Frames.Count == 1 && Math.Abs(backend.Frames[0] - 3000) < 40,
                "Only a settled pointer should request an accurate frame at the indicated source time.");
            Harness.Check(editor.Position == 0, "Hover must not seek the timeline.");
            window.MouseMove(point - new Vector(36, 0));
            window.MouseMove(new Point(1, 1)); Harness.Pump();
            Harness.RunFor(180);
            Harness.Check(backend.Frames.Count == 1, "Exiting a thumbnail cancels pending frame extraction.");
            Harness.Check(!marker.IsVisible, "Hover marker must hide on exit.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
    }

}

internal sealed class DeferredPreviewBackend : IMediaBackend, IMediaScrubBackend
{
    public List<long> Frames { get; } = [];
    public Task<Bitmap?> ReadThumbnailAsync(string path, long positionMs, CancellationToken cancellation)
    {
        Frames.Add(positionMs);
        return Task.FromResult<Bitmap?>(null);
    }

    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int completed;
    public int Completed => Volatile.Read(ref completed);
    public void Release() => gate.TrySetResult();
    public IMediaTransport CreateTransport(bool video) => new FakeTransport();
    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
    public async Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation)
    {
        await gate.Task.WaitAsync(cancellation);
        Interlocked.Increment(ref completed);
        if (asset.Kind == MediaKind.Video)
        {
            var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
            return new MediaPreview([new Bitmap(new MemoryStream(bytes))], []);
        }
        return new MediaPreview([], [0.1f, 0.3f, 0.8f, 0.4f]);
    }
}
