using System.Buffers.Binary;
using Android.Graphics;
using Android.Media;
using Bitmap = Avalonia.Media.Imaging.Bitmap;

namespace Animastory.Mobile;

internal sealed class AndroidMediaBackend() : VlcMediaBackend(960)
{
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
