namespace Animastory;

// Optional per-source details; implementations may omit values that are unavailable.
public sealed record MediaSourceMetadata(int? Width = null, int? Height = null, double? FramesPerSecond = null,
    string? Codec = null, int? SampleRate = null, int? Channels = null);

public interface IMediaSourceMetadataBackend
{
    Task<MediaSourceMetadata> ReadSourceMetadataAsync(string path, MediaAsset asset, CancellationToken cancellation);
}

public interface IMediaScrubBackend
{
    Task<Avalonia.Media.Imaging.Bitmap?> ReadThumbnailAsync(string path, long positionMs, CancellationToken cancellation);
}
