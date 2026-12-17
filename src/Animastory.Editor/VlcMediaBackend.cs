using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using LibVLCSharp.Shared;

namespace Animastory;

public abstract class VlcMediaBackend(int maxPreviewDimension) : IMediaBackend, IDisposable
{
    private readonly Lazy<LibVLC> engine = new(() => new LibVLC("--no-video-title-show"));
    private readonly SemaphoreSlim workers = new(3, 3);
    private readonly SemaphoreSlim stillWorker = new(1, 1);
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

    // Desktop can provide a precise paused frame; VLC remains the fallback on other platforms.
    protected virtual bool SupportsExactStill => false;
    protected virtual Task<Bitmap?> ExtractStillAsync(string path, long positionMs, CancellationToken cancellation) => Task.FromResult<Bitmap?>(null);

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

    private sealed class Transport : IMediaTransport, IPlaybackProbe, IVideoCutTransport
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
        private readonly DispatcherTimer pausedSeekTimer = new() { Interval = TimeSpan.FromMilliseconds(35) };
        private readonly DispatcherTimer pausedSeekFinalTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private bool pausedSeekPending;
        private int pausedSeekCount;
        private CancellationTokenSource? stillCancellation;
        private long generation;
        private bool exactMode;
        private bool muted;
        private (string Path, long InMs)? cut;
        private Bitmap? cutFrame;
        private CancellationTokenSource? cutRequest;

        private void CancelCut()
        {
            cutRequest?.Cancel();
            cutRequest = null;
            cutFrame?.Dispose();
            cutFrame = null;
            cut = null;
        }

        public void PrepareCut(string path, long inMs)
        {
            if (view is null || !owner.SupportsExactStill || cut == (path, inMs)) return;
            CancelCut();
            cut = (path, inMs);
            cutRequest = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            _ = ReadCutAsync(path, inMs, cutRequest);
        }

        private async Task ReadCutAsync(string path, long inMs, CancellationTokenSource request)
        {
            using (request)
            {
                Bitmap? frame = null;
                try
                {
                    frame = await Task.Run(async () =>
                    {
                        await owner.stillWorker.WaitAsync(request.Token).ConfigureAwait(false);
                        try { return await owner.ExtractStillAsync(path, inMs, request.Token).ConfigureAwait(false); }
                        finally { owner.stillWorker.Release(); }
                    });
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // Keep the outgoing picture if an early decode is unavailable.
                }
                if (cutRequest == request && !request.IsCancellationRequested) cutFrame = frame;
                else frame?.Dispose();
                if (cutRequest == request) cutRequest = null;
            }
        }

        public void OpenCut(string path, long inMs, long positionMs, bool playing)
        {
            if (playing && cut == (path, inMs) && cutFrame is not null && positionMs - inMs is >= 0 and < 120)
            {
                view!.SetStill(cutFrame);
                cutFrame = null;
            }
            Open(path, positionMs, playing, preserveFrame: true);
        }

        public Transport(VlcMediaBackend owner, bool video, int maxDimension)
        {
            this.owner = owner;
            pausedSeekTimer.Tick += (_, _) => ApplyPendingSeek();
            pausedSeekFinalTimer.Tick += (_, _) => FinishPausedSeekBurst();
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
        public event Action? Ended;

        public void Open(string path, long positionMs, bool playing) => Open(path, positionMs, playing, preserveFrame: false);

        private void Open(string path, long positionMs, bool playing, bool preserveFrame, bool allowExact = true)
        {
            generation++;
            Clear(preserveFrame);
            try
            {
                sourcePath = path;
                position = positionMs;
                wantsPlayback = playing;
                exactMode = allowExact && !playing && view is not null && owner.SupportsExactStill;
                if (exactMode)
                {
                    view!.FreezeFrames();
                    StartExactStill(path, position);
                }
                else if (preserveFrame) view?.ResumeFrames();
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
                    if (position != 0 && !exactMode) current.Time = position;
                    if (exactMode && !wantsPlayback) current.SetPause(true);
                    else if (!wantsPlayback && view is not null) RequestStill(current);
                    else
                    {
                        current.SetPause(!wantsPlayback);
                        current.Mute = muted || !wantsPlayback;
                    }
                });
                current.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (player == current) Failed?.Invoke("LibVLC could not play this file.");
                });
                current.EndReached += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (player == current) Ended?.Invoke();
                });
                using var media = new Media(owner.engine.Value, path, FromType.FromPath);
                if (view is null) media.AddOption(":no-video");
                // Direct rendering can fail buffer allocation while a video output is being retired.
                // Keep the software decoder's own buffers when delivering frames through callbacks.
                else media.AddOption(":no-avcodec-dr");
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
                Open(path, position, wantsPlayback, preserveFrame: view is not null);
        }

        public void Seek(long positionMs)
        {
            position = positionMs;
            if (!wantsPlayback && view is not null && owner.SupportsExactStill && sourcePath is not null)
            {
                exactMode = true;
                view.FreezeFrames();
                if (ready && player is { } paused) { paused.Mute = true; paused.SetPause(true); }
                pausedSeekPending = true;
                if (!pausedSeekTimer.IsEnabled) pausedSeekTimer.Start();
                return;
            }
            CancelExactStill();
            if (!wantsPlayback)
            {
                pausedSeekPending = true;
                pausedSeekCount++;
                if (!pausedSeekTimer.IsEnabled) pausedSeekTimer.Start();
                pausedSeekFinalTimer.Stop();
                pausedSeekFinalTimer.Start();
                return;
            }
            ApplyPendingSeek();
        }

        private void ApplyPendingSeek()
        {
            pausedSeekTimer.Stop();
            pausedSeekPending = false;
            if (exactMode && !wantsPlayback && sourcePath is { } source)
            {
                // Do not restart a running extraction on every pointer event. The timer
                // requests the newest position as soon as the current preview completes.
                if (stillCancellation is null) StartExactStill(source, position);
                return;
            }
            if (!ready || player is not { } current) return;
            if (current.State is VLCState.Ended or VLCState.Stopped && sourcePath is { } path)
            {
                Open(path, position, wantsPlayback);
                return;
            }
            current.Time = position;
            if (!wantsPlayback && view is not null) RequestStill(current);
        }

        private void FinishPausedSeekBurst()
        {
            // Keep scrub previews responsive, then rebuild only after a sustained burst goes quiet.
            // Three requests distinguish a drag/burst from an ordinary click or manual pause.
            pausedSeekFinalTimer.Stop();
            var count = pausedSeekCount;
            pausedSeekCount = 0;
            if (pausedSeekPending) ApplyPendingSeek();
            if (count >= 3 && !wantsPlayback && ready && player is not null && view is not null && sourcePath is { } source)
                Open(source, position, playing: false, preserveFrame: true);
        }

        private void CancelExactStill(bool clearFrame = true)
        {
            stillCancellation?.Cancel();
            stillCancellation?.Dispose();
            stillCancellation = null;
            if (clearFrame) view?.ClearStill();
        }

        private void StartExactStill(string path, long target)
        {
            CancelExactStill(clearFrame: false);
            var request = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            stillCancellation = request;
            var token = request.Token;
            var requestedGeneration = generation;
            _ = Task.Run(async () =>
            {
                Bitmap? frame = null;
                try
                {
                    await owner.stillWorker.WaitAsync(token).ConfigureAwait(false);
                    try { frame = await owner.ExtractStillAsync(path, target, token).ConfigureAwait(false); }
                    finally { owner.stillWorker.Release(); }
                }
                catch (Exception error) when (error is not OutOfMemoryException) { }
                Dispatcher.UIThread.Post(() =>
                {
                    if (stillCancellation != request || generation != requestedGeneration ||
                        wantsPlayback || sourcePath != path)
                    {
                        frame?.Dispose();
                        return;
                    }
                    stillCancellation = null;
                    pausedSeekTimer.Stop();
                    pausedSeekPending = false;
                    if (token.IsCancellationRequested) { frame?.Dispose(); frame = null; }
                    request.Dispose();
                    if (frame is not null) view!.SetStill(frame, current: position == target);
                    else
                    {
                        Open(path, position, playing: false, preserveFrame: true, allowExact: false);
                        view?.FinishSeek(force: true);
                    }
                    // Finish the running extraction before requesting the latest position.
                    // Intermediate frames are discarded by coordinated composition surfaces.
                    if (position != target && exactMode && sourcePath == path)
                        StartExactStill(path, position);
                });
            });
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
            if (!waitingForStill || wantsPlayback || pausedSeekPending || player is not { } current) return;
            if (Math.Abs(current.Time - position) > 35 &&
                Stopwatch.GetElapsedTime(stillRequestedAt) < TimeSpan.FromMilliseconds(450)) return;
            waitingForStill = false;
            current.SetPause(true);
        }

        public void SetPlaying(bool playing)
        {
            var wasExact = exactMode;
            if (playing) CancelExactStill(clearFrame: false);
            wantsPlayback = playing;
            waitingForStill = false;
            if (playing && wasExact)
            {
                exactMode = false;
                pausedSeekTimer.Stop();
                pausedSeekPending = false;
                view?.ResumeFrames();
                if (ready && player is { } exactPlayer)
                {
                    if (exactPlayer.State is VLCState.Ended or VLCState.Stopped && sourcePath is { } source)
                    {
                        Open(source, position, playing: true, preserveFrame: true);
                        return;
                    }
                    exactPlayer.Time = position;
                }
            }
            if (playing && pausedSeekPending) ApplyPendingSeek();
            if (playing) { pausedSeekFinalTimer.Stop(); pausedSeekCount = 0; }
            if (ready && player is not null)
            {
                player.SetPause(!playing);
                player.Mute = muted || !playing;
            }
        }

        public void SetMuted(bool value)
        {
            if (muted == value) return;
            muted = value;
            if (ready && player is { } current) current.Mute = muted || !wantsPlayback;
        }

        public void Clear() => Clear(preserveFrame: false);

        private void Clear(bool preserveFrame)
        {
            CancelCut();
            CancelExactStill(clearFrame: !preserveFrame);
            pausedSeekTimer.Stop();
            pausedSeekFinalTimer.Stop();
            pausedSeekPending = false;
            pausedSeekCount = 0;
            exactMode = false;
            generation++;
            owner.CancelPending(this);
            sourcePath = null;
            ready = false;
            waitingForStill = false;
            if (!preserveFrame) view?.Clear();
            if (player is not { } current) return;
            player = null;
            current.Mute = true;
            var scope = frameScope;
            frameScope = null;
            scope?.Retire();
            owner.Retire(current, scope);
        }

        public void Dispose()
        {
            Clear();
            view?.DisposeFrames();
            lock (owner.gate) owner.transports.Remove(this);
        }
    }
}
