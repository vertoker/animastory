using System.Buffers.Binary;
using Android.Graphics;
using Android.Media;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Bitmap = Avalonia.Media.Imaging.Bitmap;

namespace Animastory.Mobile;

internal sealed class AndroidMediaBackend() : VlcMediaBackend(960)
{
    protected override bool SupportsExactStill => true;

    private static global::Android.Graphics.Bitmap? ReadStill(string path, long positionMs, CancellationToken cancellation)
    {
        using var metadata = new MediaMetadataRetriever();
        try
        {
            metadata.SetDataSource(path);
            cancellation.ThrowIfCancellationRequested();

            var duration = long.TryParse(metadata.ExtractMetadata(MetadataKey.Duration), out var durationMs)
                ? durationMs : 0;
            var timeMs = Math.Max(0, duration > 0 ? Math.Min(positionMs, duration - 1) : positionMs);
            var width = int.TryParse(metadata.ExtractMetadata(MetadataKey.VideoWidth), out var w) ? w : 0;
            var height = int.TryParse(metadata.ExtractMetadata(MetadataKey.VideoHeight), out var h) ? h : 0;
            var rotation = int.TryParse(metadata.ExtractMetadata(MetadataKey.VideoRotation), out var r) ? r : 0;
            if (rotation is 90 or 270) (width, height) = (height, width);

            global::Android.Graphics.Bitmap? ReadFrame(long time)
            {
                cancellation.ThrowIfCancellationRequested();
                var largest = Math.Max(width, height);
                if (OperatingSystem.IsAndroidVersionAtLeast(27) && largest > 960 && width > 0 && height > 0)
                    return metadata.GetScaledFrameAtTime(time * 1000, Option.Closest,
                        Math.Max(1, (int)((long)width * 960 / largest)),
                        Math.Max(1, (int)((long)height * 960 / largest)));
                return metadata.GetFrameAtTime(time * 1000, Option.Closest);
            }

            // Some decoders return no frame at the very end. Approach the end in
            // small steps so the fallback does not skip the last available frame.
            var decoded = ReadFrame(timeMs);
            foreach (var offset in (ReadOnlySpan<long>)[1, 10, 25, 50])
            {
                if (decoded is not null || timeMs == 0) break;
                decoded = ReadFrame(Math.Max(0, timeMs - offset));
            }
            return decoded;
        }
        finally { metadata.Release(); }
    }

    protected override Task<Bitmap?> ExtractStillAsync(string path, long positionMs, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var frame = ReadStill(path, positionMs, cancellation);
        if (frame is null) return Task.FromResult<Bitmap?>(null);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return Task.FromResult<Bitmap?>(CopyStill(frame, cancellation));
        }
        finally { frame.Recycle(); }
    }

    private static Bitmap CopyStill(global::Android.Graphics.Bitmap frame, CancellationToken cancellation)
    {
        var maxDimension = Math.Max(frame.Width, frame.Height);
        if (maxDimension <= 960 && frame.GetConfig()?.Equals(global::Android.Graphics.Bitmap.Config.Argb8888) == true)
        {
            Bitmap? direct = null;
            try
            {
                var source = frame.LockPixels();
                if (source != IntPtr.Zero)
                {
                    try
                    {
                        direct = new WriteableBitmap(Avalonia.Platform.PixelFormat.Rgba8888, AlphaFormat.Opaque,
                            source, new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.RowBytes);
                    }
                    finally { frame.UnlockPixels(); }
                    cancellation.ThrowIfCancellationRequested();
                    return direct;
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
            {
                direct?.Dispose();
                direct = null;
            }
            catch
            {
                direct?.Dispose();
                throw;
            }
        }

        using var bytes = new MemoryStream();
        frame.Compress(global::Android.Graphics.Bitmap.CompressFormat.Jpeg!, 90, bytes);
        cancellation.ThrowIfCancellationRequested();
        bytes.Position = 0;
        var result = maxDimension > 960
            ? Bitmap.DecodeToWidth(bytes, Math.Max(1, (int)((long)frame.Width * 960 / maxDimension)))
            : new Bitmap(bytes);
        if (cancellation.IsCancellationRequested)
        {
            result.Dispose();
            cancellation.ThrowIfCancellationRequested();
        }
        return result;
    }

    public override Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => Task.Run(() =>
    {
        using var metadata = new MediaMetadataRetriever();
        metadata.SetDataSource(path);
        var video = metadata.ExtractMetadata(MetadataKey.HasVideo) == "yes";
        var audio = metadata.ExtractMetadata(MetadataKey.HasAudio) == "yes";
        if ((!video && !audio) || !long.TryParse(metadata.ExtractMetadata(MetadataKey.Duration), out var duration) || duration <= 0)
            throw new InvalidDataException("Choose a video or audio file with a known duration.");
        return new MediaInfo(video ? MediaKind.Video : MediaKind.Audio, duration, audio);
    }, cancellation);

    public override Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) => Task.Run(() =>
    {
        var frames = new List<Bitmap>();
        try
        {
            if (asset.Kind == MediaKind.Video)
            {
                using var metadata = new MediaMetadataRetriever();
                metadata.SetDataSource(path);
                for (var index = 0; index < MediaPreview.FrameCount; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var timeUs = (2 * index + 1) * asset.DurationMs * 500 / MediaPreview.FrameCount;
                    using var frame = OperatingSystem.IsAndroidVersionAtLeast(27)
                        ? metadata.GetScaledFrameAtTime(timeUs, Option.Closest, 192, 108)
                        : metadata.GetFrameAtTime(timeUs, Option.Closest);
                    if (frame is null) continue;
                    using var bytes = new MemoryStream();
                    frame.Compress(global::Android.Graphics.Bitmap.CompressFormat.Jpeg!, 75, bytes);
                    bytes.Position = 0;
                    frames.Add(Bitmap.DecodeToWidth(bytes, 192));
                }
            }
            return new MediaPreview(frames, asset.HasAudio ? ReadPeaks(path, asset.DurationMs, cancellation) : []);
        }
        catch
        {
            foreach (var frame in frames) frame.Dispose();
            throw;
        }
    }, cancellation);

    private static float[] ReadPeaks(string path, long durationMs, CancellationToken cancellation)
    {
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(path);
        for (var track = 0; track < extractor.TrackCount; track++)
        {
            using var format = extractor.GetTrackFormat(track);
            var mime = format.GetString(MediaFormat.KeyMime);
            if (mime?.StartsWith("audio/", StringComparison.Ordinal) != true) continue;
            extractor.SelectTrack(track);
            using var decoder = MediaCodec.CreateDecoderByType(mime);
            decoder.Configure(format, null, (MediaCrypto?)null, MediaCodecConfigFlags.None);
            decoder.Start();
            try { return DecodePeaks(extractor, decoder, durationMs, cancellation); }
            finally { decoder.Stop(); }
        }
        return [];
    }

    private static float[] DecodePeaks(MediaExtractor extractor, MediaCodec decoder, long durationMs, CancellationToken cancellation)
    {
        var peaks = new float[MediaPreview.PeakCount];
        var bytes = Array.Empty<byte>();
        var channels = 1;
        var rate = 48000;
        var encoding = Encoding.Pcm16bit;
        var inputEnded = false;
        using var info = new MediaCodec.BufferInfo();
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!inputEnded && decoder.DequeueInputBuffer(5000) is var input && input >= 0)
            {
                using var buffer = decoder.GetInputBuffer(input)!;
                var size = extractor.ReadSampleData(buffer, 0);
                inputEnded = size < 0;
                decoder.QueueInputBuffer(input, 0, Math.Max(0, size), inputEnded ? 0 : extractor.SampleTime,
                    inputEnded ? MediaCodecBufferFlags.EndOfStream : 0);
                if (!inputEnded) extractor.Advance();
            }

            var output = decoder.DequeueOutputBuffer(info, 5000);
            if (output == (int)MediaCodecInfoState.OutputFormatChanged)
            {
                using var format = decoder.OutputFormat;
                channels = format.GetInteger(MediaFormat.KeyChannelCount);
                rate = format.GetInteger(MediaFormat.KeySampleRate);
                if (OperatingSystem.IsAndroidVersionAtLeast(24) && format.ContainsKey(MediaFormat.KeyPcmEncoding))
                    encoding = (Encoding)format.GetInteger(MediaFormat.KeyPcmEncoding);
            }
            if (output < 0) continue;
            using (var buffer = decoder.GetOutputBuffer(output))
            {
                if (buffer is not null && info.Size > 0)
                {
                    if (bytes.Length < info.Size) bytes = new byte[info.Size];
                    buffer.Position(info.Offset);
                    buffer.Get(bytes, 0, info.Size);
                    Accumulate(peaks, bytes.AsSpan(0, info.Size), info.PresentationTimeUs, durationMs, channels, rate, encoding);
                }
            }
            decoder.ReleaseOutputBuffer(output, false);
            if ((info.Flags & MediaCodecBufferFlags.EndOfStream) != 0) return peaks;
        }
    }

    private static void Accumulate(float[] peaks, ReadOnlySpan<byte> samples, long timeUs, long durationMs,
        int channels, int rate, Encoding encoding)
    {
        var size = encoding switch { Encoding.Pcm8bit => 1, Encoding.PcmFloat => 4, _ => 2 };
        var frameSize = size * channels;
        for (var offset = 0; offset + frameSize <= samples.Length; offset += frameSize)
        {
            var timestamp = timeUs + offset / frameSize * 1_000_000L / rate;
            var bin = (int)Math.Clamp(timestamp * peaks.Length / (durationMs * 1000), 0, peaks.Length - 1);
            for (var channel = 0; channel < channels; channel++)
            {
                var value = samples[(offset + channel * size)..];
                var peak = encoding switch
                {
                    Encoding.Pcm8bit => (value[0] - 128) / 128f,
                    Encoding.PcmFloat => BinaryPrimitives.ReadSingleLittleEndian(value),
                    _ => BinaryPrimitives.ReadInt16LittleEndian(value) / 32768f
                };
                if (float.IsFinite(peak)) peaks[bin] = Math.Max(peaks[bin], Math.Min(1, Math.Abs(peak)));
            }
        }
    }
}
