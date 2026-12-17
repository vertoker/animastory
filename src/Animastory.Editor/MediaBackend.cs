using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace Animastory;

public sealed record MediaInfo(MediaKind Kind, long DurationMs, bool HasAudio, bool IsStill = false);

public sealed record MediaPreview(IReadOnlyList<Bitmap> Frames, float[] Peaks) : IDisposable
{
    public const int PeakCount = 384;
    public const int FrameCount = 6;
    public void Dispose()
    {
        foreach (var frame in Frames) frame.Dispose();
    }
}

public interface IMediaBackend
{
    bool SupportsVideoComposition => false;
    IMediaTransport CreateTransport(bool video);
    Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation);
    Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation);
}

// Optional handoff between adjacent sources. A genuine gap still calls Clear.
internal interface IVideoCutTransport
{
    void PrepareCut(string path, long inMs);
    void OpenCut(string path, long inMs, long positionMs, bool playing);
}

public interface IMediaTransport : IDisposable
{
    Control? Surface { get; }
    long? PlaybackPositionMs { get; }
    event Action<string>? Failed;
    event Action? Ended { add { } remove { } }
    void Open(string path, long positionMs, bool playing);
    void Seek(long positionMs);
    void SetPlaying(bool playing);
    void SetMuted(bool muted) { }
    void Clear();
}
