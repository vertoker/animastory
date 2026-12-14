using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media.Imaging;

namespace Animastory;

internal sealed class DesktopMediaBackend() : VlcMediaBackend(1280), IMediaSourceMetadataBackend, IMediaScrubBackend
{
    protected override bool SupportsExactStill => true;

    protected override Task<Bitmap?> ExtractStillAsync(string path, long positionMs, CancellationToken cancellation) =>
        ReadStillAsync(path, positionMs, 1280, cancellation);

    public Task<Bitmap?> ReadThumbnailAsync(string path, long positionMs, CancellationToken cancellation) =>
        ReadStillAsync(path, positionMs, 288, cancellation);

    private static async Task<Bitmap?> ReadStillAsync(string path, long positionMs, int edge, CancellationToken cancellation)
    {
        var scale = $"scale='min({edge},iw)':'min({edge},ih)':force_original_aspect_ratio=decrease";
        async Task<Bitmap?> ReadFrame(Stream output)
        {
            using var memory = new MemoryStream();
            await output.CopyToAsync(memory, cancellation);
            memory.Position = 0;
            return memory.Length > 0 ? new Bitmap(memory) : null;
        }

        var frame = await RunAsync("ffmpeg",
            ["-v", "error", "-ss", (positionMs / 1000d).ToString("0.000", CultureInfo.InvariantCulture), "-i", path,
             "-map", "0:V:0", "-frames:v", "1", "-vf", scale,
             "-f", "image2pipe", "-vcodec", "mjpeg", "pipe:1"], ReadFrame, cancellation, allowEmptyResult: true);
        if (frame is not null || positionMs <= 0) return frame;

        // A timestamp after the last frame can still be inside the media duration.
        // Decode only the short window preceding that timestamp backwards.
        return await RunAsync("ffmpeg",
            ["-v", "error", "-ss", (Math.Max(0, positionMs - 250) / 1000d).ToString("0.000", CultureInfo.InvariantCulture),
             "-t", "0.3", "-i", path, "-map", "0:V:0", "-frames:v", "1",
             "-vf", scale + ",reverse", "-f", "image2pipe", "-vcodec", "mjpeg", "pipe:1"], ReadFrame, cancellation);
    }

    public override Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => RunAsync("ffprobe",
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

    public Task<MediaSourceMetadata> ReadSourceMetadataAsync(string path, MediaAsset asset, CancellationToken cancellation) =>
        RunAsync("ffprobe", ["-v", "error", "-show_entries",
            "stream=codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate,sample_rate,channels:stream_disposition=attached_pic",
            "-of", "json", path], async output =>
        {
            using var json = await JsonDocument.ParseAsync(output, cancellationToken: cancellation);
            if (!json.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
                return new MediaSourceMetadata();
            foreach (var stream in streams.EnumerateArray())
            {
                var type = ReadString(stream, "codec_type");
                if (type != (asset.Kind == MediaKind.Video ? "video" : "audio")) continue;
                if (type == "video" && stream.TryGetProperty("disposition", out var disposition) &&
                    ReadInt(disposition, "attached_pic") == 1) continue;
                var fps = ParseRate(ReadString(stream, "avg_frame_rate")) ?? ParseRate(ReadString(stream, "r_frame_rate"));
                return new MediaSourceMetadata(ReadInt(stream, "width"), ReadInt(stream, "height"),
                    asset.IsStill ? null : fps, ReadString(stream, "codec_name"), ReadInt(stream, "sample_rate"), ReadInt(stream, "channels"));
            }
            return new MediaSourceMetadata();
        }, cancellation);

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? ReadInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out number) ? number : null;
    }

    private static double? ParseRate(string? value)
    {
        var parts = value?.Split('/');
        if (parts is null || parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) || denominator <= 0) return null;
        var rate = numerator / denominator;
        return double.IsFinite(rate) && rate > 0 ? rate : null;
    }

    public override async Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation)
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
        CancellationToken cancellation, bool allowEmptyResult = false)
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
            try
            {
                await process.WaitForExitAsync(cancellation);
                if (process.ExitCode == 0 || (allowEmptyResult && result is null)) return result;
                throw new InvalidDataException((await errors).Trim());
            }
            catch
            {
                if (result is IDisposable disposable) disposable.Dispose();
                throw;
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
