using System.Text.Json;
using Animastory;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void SourcePreviewKeepsTimelinePosition()
    {
        foreach (var compact in new[] { false, true })
        {
            var id = "qa-audition-" + compact.ToString().ToLowerInvariant();
            var file = Path.Combine(Harness.Directory, id + ".mp4");
            File.WriteAllBytes(file, [1, 2, 3]);
            var backend = new AuditionBackend();
            var editor = new EditorView(backend, AppSettings.Load(), compact);
            var window = Harness.Show(editor, compact ? 320 : 1180, compact ? 580 : 760);
            try
            {
                Harness.Wait(editor.OpenFromProjectsAsync(id));
                Harness.Wait(editor.RunAutomationAsync(new EditorCommand("import", Project: id, Value: file), CancellationToken.None));
                Harness.Wait(editor.RunAutomationAsync(new EditorCommand("seek", Project: id, TimeMs: 2500), CancellationToken.None));
                editor.DesktopShowSection("Media");
                window.UpdateLayout();
                var list = editor.GetVisualDescendants().OfType<ListBox>().Single(box => box.IsEffectivelyVisible);
                Click(window, list.ContainerFromIndex(0)!);
                var open = editor.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Preview source");
                if (compact) Harness.Check(open.Bounds.Width >= 44 && open.Bounds.Height >= 44, "Preview must have a full touch target.");
                Click(window, open);
                var preview = editor.GetVisualDescendants().OfType<MediaSourcePreviewView>().Single();
                var transport = backend.Last!;
                var position = preview.GetVisualDescendants().OfType<Slider>().Single();
                Harness.Check(!transport.Playing && transport.OpenedAt == 0, "Opening a source must start paused.");
                position.Value = 3400;
                Harness.Check(transport.SeekedTo == 3400, "The source must seek independently.");
                Click(window, PreviewButton("Play"));
                Harness.Check(transport.Playing, "The source should start playing on demand.");
                editor.PauseMedia();
                Harness.Check(!transport.Playing, "Backgrounding the editor must pause the source.");
                Click(window, PreviewButton("Play"));
                transport.Finish();
                Click(window, PreviewButton("Play"));
                Harness.Check(transport.Playing && transport.OpenedAt == 0, "Play after EOF must restart the source.");
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                WaitUntil(() => !preview.IsAttachedToVisualTree());
                var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(read);
                var state = JsonSerializer.SerializeToElement(read.Result);
                Harness.Check(transport.Disposed && state.GetProperty("positionMs").GetInt64() == 2500 &&
                    state.GetProperty("clips").GetArrayLength() == 1 && list.SelectedIndex == 0,
                    "Closing the source must release playback and return to the same media selection and edit.");

                Button PreviewButton(string label) => preview.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == label);
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }

    private sealed class AuditionBackend : IMediaBackend
    {
        public AuditionTransport? Last { get; private set; }
        public IMediaTransport CreateTransport(bool video) => Last = new AuditionTransport();
        public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => Task.FromResult(new MediaInfo(MediaKind.Video, 5000, false));
        public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) =>
            Task.FromResult(new MediaPreview([], []));
    }

    private sealed class AuditionTransport : IMediaTransport
    {
        public Control Surface { get; } = new Border();
        public long? PlaybackPositionMs => null;
        public bool Playing { get; private set; }
        public bool Disposed { get; private set; }
        public long OpenedAt { get; private set; } = -1;
        public long SeekedTo { get; private set; } = -1;
        public event Action<string>? Failed { add { } remove { } }
        public event Action? Ended;

        public void Open(string path, long positionMs, bool playing)
        {
            OpenedAt = positionMs;
            Playing = playing;
        }

        public void Seek(long positionMs) => SeekedTo = positionMs;
        public void SetPlaying(bool playing) => Playing = playing;
        public void Clear() => Playing = false;
        public void Dispose() { Clear(); Disposed = true; }
        public void Finish() { Clear(); Ended?.Invoke(); }
    }
}
