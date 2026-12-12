using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace Animastory;

public abstract class VlcMediaBackend(int maxPreviewDimension) : IMediaBackend, IDisposable
{
    private readonly Lazy<LibVLC> engine = new(() => new LibVLC("--no-video-title-show"));

    public bool SupportsVideoComposition => true;
    public IMediaTransport CreateTransport(bool video) => new Transport(engine, video, maxPreviewDimension);

    public abstract Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation);
    public abstract Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation);

    public void Dispose()
    {
        if (engine.IsValueCreated) engine.Value.Dispose();
    }

    private sealed class Transport : IMediaTransport, IPlaybackProbe
    {
        private readonly Lazy<LibVLC> engine;
        private readonly VlcVideoSurface? view;
        private MediaPlayer? player;
        private string? sourcePath;
        private long position;
        private long stillRequestedAt;
        private bool wantsPlayback;
        private bool ready;
        private bool waitingForStill;
        private long generation;

        public Transport(Lazy<LibVLC> engine, bool video, int maxDimension)
        {
            this.engine = engine;
            if (!video) return;
            view = new VlcVideoSurface(maxDimension);
            view.FramePresented += OnFramePresented;
        }

        public Control? Surface => view;
        public long? PlaybackPositionMs => ready && player is { IsPlaying: true, Time: >= 0 } current ? current.Time : null;
        public bool IsPlaying => ready && player is { IsPlaying: true };
        public long? PositionMs => PlaybackPositionMs;
        public long Generation => generation;
        public event Action<string>? Failed;

        public void Open(string path, long positionMs, bool playing)
        {
            generation++;
            Clear();
            try
            {
                sourcePath = path;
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
            if (current.State is VLCState.Ended or VLCState.Stopped && sourcePath is { } path)
            {
                Open(path, positionMs, wantsPlayback);
                return;
            }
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
            sourcePath = null;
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
