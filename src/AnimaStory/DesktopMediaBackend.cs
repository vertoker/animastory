using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace AnimaStory;

internal sealed class DesktopMediaBackend : IMediaBackend, IDisposable
{
    private readonly Lazy<LibVLC> engine = new(() => new LibVLC("--no-video-title-show"));

    public bool SupportsVideoComposition => true;
    public IMediaTransport CreateTransport(bool video) => new Transport(engine, video);

    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => RunAsync("ffprobe",
        ["-v", "error", "-show_entries", "format=duration:stream=codec_type:stream_disposition=attached_pic", "-of", "json", path],
        async output =>
        {
            using var json = await JsonDocument.ParseAsync(output, cancellationToken: cancellation);
            var root = json.RootElement;
            var video = false;
            var audio = false;
            foreach (var stream in root.GetProperty("streams").EnumerateArray())
            {
                var type = stream.GetProperty("codec_type").GetString();
                audio |= type == "audio";
                video |= type == "video" && (!stream.TryGetProperty("disposition", out var disposition) ||
                    !disposition.TryGetProperty("attached_pic", out var attached) || attached.GetInt32() == 0);
            }
            if ((!audio && !video) || !root.GetProperty("format").TryGetProperty("duration", out var duration) ||
                !double.TryParse(duration.GetString(), CultureInfo.InvariantCulture, out var seconds) ||
                !double.IsFinite(seconds) || seconds <= 0)
                throw new InvalidDataException("Choose a video or audio file with a known duration.");
            return new MediaInfo(video ? MediaKind.Video : MediaKind.Audio, (long)(seconds * 1000), audio);
        }, cancellation);

    public async Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation)
    {
        var frames = new List<Bitmap>();
        try
        {
            if (asset.Kind == MediaKind.Video)
            {
                for (var index = 0; index < MediaPreview.FrameCount; index++)
                {
                    var second = (index + 0.5) * asset.DurationMs / (1000 * MediaPreview.FrameCount);
                    var frame = await RunAsync("ffmpeg", ["-v", "error", "-ss", second.ToString("0.000", CultureInfo.InvariantCulture),
                        "-i", path, "-map", "0:V:0", "-frames:v", "1", "-vf", "scale=192:108:force_original_aspect_ratio=decrease",
                        "-f", "image2pipe", "-vcodec", "mjpeg", "pipe:1"], async output =>
                    {
                        using var memory = new MemoryStream();
                        await output.CopyToAsync(memory, cancellation);
                        memory.Position = 0;
                        return memory.Length > 0 ? new Bitmap(memory) : null;
                    }, cancellation);
                    if (frame is not null) frames.Add(frame);
                }
            }

            var peaks = !asset.HasAudio ? [] : await RunAsync("ffmpeg", ["-v", "error", "-i", path,
                "-map", "0:a:0", "-ac", "1", "-ar", "8000", "-f", "s16le", "pipe:1"], async output =>
            {
                var values = new float[MediaPreview.PeakCount];
                var buffer = new byte[16384];
                var samples = Math.Max(1L, asset.DurationMs * 8);
                long sample = 0;
                int count;
                while ((count = await output.ReadAtLeastAsync(buffer, buffer.Length, false, cancellation)) > 0)
                {
                    for (var index = 0; index + 1 < count; index += 2)
                    {
                        var bin = (int)Math.Min(values.Length - 1, sample++ * values.Length / samples);
                        var peak = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(index, 2))) / 32768f;
                        values[bin] = Math.Max(values[bin], peak);
                    }
                }
                return values;
            }, cancellation);
            return new MediaPreview(frames, peaks);
        }
        catch
        {
            foreach (var frame in frames) frame.Dispose();
            throw;
        }
    }

    private static async Task<T> RunAsync<T>(string executable, string[] arguments, Func<Stream, Task<T>> read,
        CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new InvalidOperationException("Install FFmpeg and add ffmpeg and ffprobe to PATH.", error);
        }
        var errors = process.StandardError.ReadToEndAsync(cancellation);
        try
        {
            var result = await read(process.StandardOutput.BaseStream);
            await process.WaitForExitAsync(cancellation);
            if (process.ExitCode == 0) return result;
            if (result is IDisposable disposable) disposable.Dispose();
            throw new InvalidDataException((await errors).Trim());
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    public void Dispose()
    {
        if (engine.IsValueCreated) engine.Value.Dispose();
    }

    private sealed class Transport : IMediaTransport
    {
        private readonly Lazy<LibVLC> engine;
        private readonly DesktopVideoSurface? view;
        private MediaPlayer? player;
        private long position;
        private long stillRequestedAt;
        private bool wantsPlayback;
        private bool ready;
        private bool waitingForStill;

        public Transport(Lazy<LibVLC> engine, bool video)
        {
            this.engine = engine;
            if (!video) return;
            view = new DesktopVideoSurface();
            view.FramePresented += OnFramePresented;
        }

        public Control? Surface => view;
        public long? PlaybackPositionMs => ready && player is { IsPlaying: true, Time: >= 0 } current ? current.Time : null;
        public event Action<string>? Failed;

        public void Open(string path, long positionMs, bool playing)
        {
            Clear();
            try
            {
                position = positionMs;
                wantsPlayback = playing;
                var current = new MediaPlayer(engine.Value);
                player = current;
                view?.Attach(current);
                current.Mute = true;
                current.Playing += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (player != current || ready) return;
                    ready = true;
                    view?.ReadAspect(current);
                    if (position > 0) current.Time = position;
                    if (!wantsPlayback && view is not null) RequestStill(current);
                    else
                    {
                        current.SetPause(!wantsPlayback);
                        current.Mute = !wantsPlayback;
                    }
                });
                current.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (player == current) Failed?.Invoke("LibVLC could not play this file.");
                });
                using var media = new Media(engine.Value, path, FromType.FromPath);
                if (view is null) media.AddOption(":no-video");
                if (!current.Play(media)) throw new InvalidDataException("LibVLC could not open this file.");
            }
            catch (Exception error)
            {
                Clear();
                Failed?.Invoke(error.Message);
            }
        }

        public void Seek(long positionMs)
        {
            position = positionMs;
            if (!ready || player is not { } current) return;
            current.Time = positionMs;
            if (!wantsPlayback && view is not null) RequestStill(current);
        }

        private void RequestStill(MediaPlayer current)
        {
            // A paused player needs to decode the new frame before it can hold it.
            waitingForStill = true;
            stillRequestedAt = Stopwatch.GetTimestamp();
            current.Mute = true;
            current.SetPause(false);
        }

        private void OnFramePresented()
        {
            if (!waitingForStill || wantsPlayback || player is not { } current) return;
            if (Math.Abs(current.Time - position) > 140 &&
                Stopwatch.GetElapsedTime(stillRequestedAt) < TimeSpan.FromMilliseconds(450)) return;
            waitingForStill = false;
            current.SetPause(true);
        }

        public void SetPlaying(bool playing)
        {
            wantsPlayback = playing;
            waitingForStill = false;
            if (ready && player is not null)
            {
                player.SetPause(!playing);
                player.Mute = !playing;
            }
        }

        public void Clear()
        {
            ready = false;
            waitingForStill = false;
            if (player is not { } current) return;
            player = null;
            current.Stop();
            current.Dispose();
            view?.Clear();
        }

        public void Dispose() => Clear();
    }
}
