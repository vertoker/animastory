using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace Animastory;

public abstract class VlcMediaBackend(int maxPreviewDimension) : IMediaBackend, IDisposable
{
    private readonly Lazy<LibVLC> engine = new(() => new LibVLC("--no-video-title-show"));
    private readonly SemaphoreSlim workers = new(3, 3);
    private readonly object gate = new();
    private readonly HashSet<Transport> transports = [];
    private readonly Dictionary<Transport, long> pending = [];
    private int outstanding;
    private int retiring;
    private bool disposed;
    private bool engineDisposed;

    private void DisposeEngineIfIdle()
    {
        if (outstanding != 0 || !disposed || engineDisposed) return;
        engineDisposed = true;
        if (engine.IsValueCreated) engine.Value.Dispose();
    }

    private bool ReserveOrQueue(Transport transport, long generation)
    {
        lock (gate)
        {
            if (disposed) return false;
            if (retiring >= 24)
            {
                pending[transport] = generation;
                return false;
            }
            pending.Remove(transport);
            outstanding++;
            return true;
        }
    }

    private void CancelPending(Transport transport)
    {
        lock (gate) pending.Remove(transport);
    }

    private void Release(bool retired)
    {
        KeyValuePair<Transport, long>[] retry;
        lock (gate)
        {
            outstanding--;
            if (retired) retiring--;
            DisposeEngineIfIdle();
            retry = disposed ? [] : pending.ToArray();
            pending.Clear();
        }
        foreach (var request in retry)
            Dispatcher.UIThread.Post(() => request.Key.Retry(request.Value));
    }

    private void Retire(MediaPlayer player, VlcVideoSurface.FrameScope? scope)
    {
        lock (gate) retiring++;
        _ = Task.Run(async () =>
        {
            await workers.WaitAsync().ConfigureAwait(false);
            try
            {
                try { player.Stop(); }
                finally { try { player.Dispose(); } finally { scope?.Dispose(); } }
            }
            catch (Exception error) { Trace.TraceError("LibVLC retirement failed: {0}", error.GetType().Name); }
            finally { workers.Release(); Release(retired: true); }
        });
    }


    public bool SupportsVideoComposition => true;
    public IMediaTransport CreateTransport(bool video)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var transport = new Transport(this, video, maxPreviewDimension);
            transports.Add(transport);
            return transport;
        }
    }

    public abstract Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation);
    public abstract Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation);

    public void Dispose()
    {
        Transport[] snapshot;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            snapshot = [.. transports];
        }
        foreach (var transport in snapshot) transport.Dispose();
        lock (gate)
        {
            DisposeEngineIfIdle();
        }
    }

    private sealed class Transport : IMediaTransport, IPlaybackProbe
    {
        private readonly VlcMediaBackend owner;
        private VlcVideoSurface.FrameScope? frameScope;
        private readonly VlcVideoSurface? view;
        private MediaPlayer? player;
        private string? sourcePath;
        private long position;
        private long stillRequestedAt;
        private bool wantsPlayback;
        private bool ready;
        private bool waitingForStill;
        private long generation;

        public Transport(VlcMediaBackend owner, bool video, int maxDimension)
        {
            this.owner = owner;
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
                if (!owner.ReserveOrQueue(this, generation)) return;
                MediaPlayer current;
                try { current = new MediaPlayer(owner.engine.Value); }
                catch { owner.Release(retired: false); throw; }
                player = current;
                frameScope = view?.Attach(current);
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
                using var media = new Media(owner.engine.Value, path, FromType.FromPath);
                if (view is null) media.AddOption(":no-video");
                if (!current.Play(media)) throw new InvalidDataException("LibVLC could not open this file.");
            }
            catch (Exception error)
            {
                Clear();
                Failed?.Invoke(error.Message);
            }
        }

        public void Retry(long requestedGeneration)
        {
            if (generation == requestedGeneration && sourcePath is { } path && player is null)
                Open(path, position, wantsPlayback);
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
            generation++;
            owner.CancelPending(this);
            sourcePath = null;
            ready = false;
            waitingForStill = false;
            if (player is not { } current) return;
            player = null;
            current.Mute = true;
            var scope = frameScope;
            frameScope = null;
            scope?.Retire();
            view?.Clear();
            owner.Retire(current, scope);
        }

        public void Dispose()
        {
            Clear();
            lock (owner.gate) owner.transports.Remove(this);
        }
    }
}
