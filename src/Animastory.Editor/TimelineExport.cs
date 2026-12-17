using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Animastory;

internal enum ExportKind { Movie, SilentVideo, Audio, Interchange }

internal static class TimelineExport
{
    private static string N(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
    private static string Seconds(long ms) => N(ms / 1000d);

    internal static async Task WriteAsync(TimelineDocument document, Func<MediaAsset, string> resolve, string destination,
        ExportKind kind, Guid? trackId, IProgress<double>? progress, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (trackId is Guid id && !document.Tracks.Any(t => t.Id == id)) throw new ArgumentException("Unknown track.", nameof(trackId));
        cancellation.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(destination);
        if (File.Exists(target) || Directory.Exists(target)) throw new IOException("The destination already exists. Choose a new name.");
        var tracks = document.Tracks.Where(t => !t.Disabled && (trackId is null || t.Id == trackId)).ToArray();
        var selected = document.Clips.Where(c => tracks.Any(t => t.Id == document.TrackFor(c)) && kind switch
        {
            ExportKind.Movie => c.Asset.Kind == MediaKind.Video || c.Audible,
            ExportKind.SilentVideo => c.Asset.Kind == MediaKind.Video,
            ExportKind.Audio => c.Audible,
            ExportKind.Interchange => true,
            _ => false
        }).ToArray();
        var paths = selected.Select(c => c.Asset).Distinct().ToDictionary(a => a, a => Path.GetFullPath(resolve(a)));
        foreach (var clip in selected)
            if (!File.Exists(paths[clip.Asset])) throw new FileNotFoundException("Media file is missing.", paths[clip.Asset]);
        if (document.DurationMs <= 0) throw new InvalidOperationException("The timeline is empty.");
        var directory = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        var temporary = Path.Combine(directory, ".animastory-export-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            progress?.Report(0);
            if (kind == ExportKind.Interchange)
                await WriteXmlAsync(document, tracks, selected, paths, temporary, cancellation);
            else
            {
                var inputs = selected.Where(c => kind switch
                {
                    ExportKind.SilentVideo => c.Asset.Kind == MediaKind.Video,
                    ExportKind.Audio => c.Audible,
                    _ => true
                }).OrderBy(c => c.StartMs).ToArray();
                if (inputs.Length > BatchSize)
                    await RenderBatchesAsync(document.DurationMs, tracks, inputs, paths, temporary, kind, progress, cancellation);
                else await RenderAsync(document.DurationMs, tracks, inputs, paths, temporary, kind, progress, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: false);
            progress?.Report(1);
        }
        finally { File.Delete(temporary); }
    }

    // One long filter graph keeps every decoder alive. Split on a multiple of three frames
    // (100 ms at 30 fps), keeping clips straddling a boundary and advancing their source in.
    private const int BatchSize = 24;
    private sealed class SliceProgress(IProgress<double>? target, double from, double length) : IProgress<double>
    {
        public void Report(double value) => target?.Report(from + value * length);
    }

    private static async Task RenderBatchesAsync(long duration, TimelineTrack[] tracks, TimelineClip[] sorted,
        Dictionary<MediaAsset, string> paths, string output, ExportKind kind, IProgress<double>? progress, CancellationToken cancellation)
    {
        var staging = Directory.CreateTempSubdirectory("animastory-render-");
        try
        {
            long start = 0;
            var manifest = new StringBuilder("ffconcat version 1.0\n");
            var part = 0;
            while (start < duration)
            {
                cancellation.ThrowIfCancellationRequested();
                var pending = sorted.Where(c => c.EndMs > start);
                var boundary = pending.Skip(BatchSize).FirstOrDefault();
                var end = boundary is null ? duration : boundary.StartMs / 100 * 100;
                if (end <= start)
                {
                    // More than one batch already active at this instant. Advance to the next distinct group.
                    var next = pending.FirstOrDefault(c => c.StartMs >= start + 100);
                    end = next is null ? duration : next.StartMs / 100 * 100;
                }
                var slice = pending.TakeWhile(c => c.StartMs < end).Select(c =>
                {
                    var first = Math.Max(start, c.StartMs);
                    return c with { InMs = c.Asset.IsStill ? 0 : c.SourceTime(first), StartMs = first - start,
                        LengthMs = Math.Min(end, c.EndMs) - first };
                }).ToArray();
                var name = $"segment-{part++:D6}.mkv";
                await RenderAsync(end - start, tracks, slice, paths, Path.Combine(staging.FullName, name), kind,
                    new SliceProgress(progress, .96 * start / duration, .96 * (end - start) / duration), cancellation, true);
                manifest.Append("file ").Append(name).Append("\nduration ").Append(Seconds(end - start)).Append('\n');
                start = end;
            }
            var file = Path.Combine(staging.FullName, "segments.ffconcat");
            await File.WriteAllTextAsync(file, manifest.ToString(), cancellation);
            var join = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (var arg in new[] { "-v", "error", "-nostdin", "-y", "-f", "concat", "-safe", "1", "-i", file,
                "-c:v", "copy", "-c:a", kind == ExportKind.Audio ? "pcm_s16le" : "aac", "-t", Seconds(duration),
                "-progress", "pipe:1", "-f", kind == ExportKind.Audio ? "wav" : "mp4", output }) join.ArgumentList.Add(arg);
            await RunAsync(join, duration, new SliceProgress(progress, .96, .04), cancellation);
        }
        finally { staging.Delete(recursive: true); }
    }

    private static async Task RenderAsync(long duration, TimelineTrack[] tracks, TimelineClip[] clips,
        Dictionary<MediaAsset, string> paths, string output, ExportKind kind, IProgress<double>? progress, CancellationToken cancellation,
        bool intermediate = false)
    {
        var video = kind is ExportKind.Movie or ExportKind.SilentVideo;
        var audio = kind is ExportKind.Movie or ExportKind.Audio;
        var ordered = tracks.OrderBy(t => t.Order).ThenBy(t => t.Id)
            .SelectMany(t => clips.Where(c => (c.TrackId == Guid.Empty ? (c.Asset.Kind == MediaKind.Video ? TimelineDocument.MainVideo.Id : TimelineDocument.MainAudio.Id) : c.TrackId) == t.Id).OrderBy(c => c.StartMs)).ToArray();
        var inputs = ordered.Where(c => (video && c.Asset.Kind == MediaKind.Video) || (audio && c.Audible)).ToArray();
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        void Add(params string[] args) { foreach (var arg in args) psi.ArgumentList.Add(arg); }
        Add("-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-filter_complex_threads", "1");
        foreach (var clip in inputs)
        {
            if (clip.Asset.IsStill) Add("-loop", "1", "-framerate", "30");
            Add("-threads", "1", "-i", paths[clip.Asset]);
        }
        var filters = new List<string>();
        if (video)
        {
            filters.Add($"color=c=black:s=1280x720:r=30:d={Seconds(duration)}[base0]");
            var layer = 0;
            for (var i = 0; i < inputs.Length; i++)
            {
                var c = inputs[i]; if (c.Asset.Kind != MediaKind.Video) continue;
                var v = c.Visual;
                var angle = N(v.Rotation * Math.PI / 180);
                var rotate = v.Rotation == 0 ? "" : $",rotate={angle}:ow=ceil(rotw({angle})/2)*2:oh=ceil(roth({angle})/2)*2:c=none";
                // The first project frame whose timestamp is at or after the boundary.
                // Comparing floating t against decimal seconds can miss a frame at an exact cut.
                var first = (c.StartMs * 30 + 999) / 1000;
                var after = (c.EndMs * 30 + 999) / 1000;
                filters.Add($"[{i}:v]trim=start={(c.Asset.IsStill ? "0" : Seconds(c.InMs))}:duration={Seconds(c.LengthMs)},setpts=PTS-STARTPTS,fps=30:eof_action=pass,setpts=PTS+{first},scale=w='trunc(min(1280/iw,720/ih)*iw*{N(v.ScaleX)}/2)*2':h='trunc(min(1280/iw,720/ih)*ih*{N(v.ScaleY)}/2)*2',setsar=1,format=rgba{rotate},colorchannelmixer=aa={N(v.Opacity)}[v{layer}]");
                filters.Add($"[base{layer}][v{layer}]overlay=x='(W-w)/2+{N(v.X)}*W':y='(H-h)/2+{N(v.Y)}*H':eof_action=repeat:repeatlast=1:enable='gte(n,{first})*lt(n,{after})'[base{layer + 1}]");
                layer++;
            }
            filters.Add($"[base{layer}]format=yuv420p[vout]");
        }
        if (audio)
        {
            var labels = new List<string>();
            for (var i = 0; i < inputs.Length; i++)
            {
                var c = inputs[i]; if (!c.Audible) continue;
                filters.Add($"[{i}:a]atrim=start={Seconds(c.InMs)}:duration={Seconds(c.LengthMs)},asetpts=PTS-STARTPTS,aresample=48000,adelay={c.StartMs}:all=1[a{i}]");
                labels.Add($"[a{i}]");
            }
            filters.Add($"anullsrc=r=48000:cl=stereo,atrim=duration={Seconds(duration)}[silence]");
            filters.Add($"[silence]{string.Concat(labels)}amix=inputs={labels.Count + 1}:duration=first:normalize=0,atrim=duration={Seconds(duration)}[aout]");
        }
        Add("-filter_complex", string.Join(';', filters));
        if (video) Add("-map", "[vout]", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-r", "30");
        if (audio) Add("-map", "[aout]", "-c:a", intermediate || kind == ExportKind.Audio ? "pcm_s16le" : "aac");
        Add("-t", Seconds(duration), "-progress", "pipe:1", "-f", intermediate ? "matroska" : kind == ExportKind.Audio ? "wav" : "mp4", output);
        await RunAsync(psi, duration, progress, cancellation);
    }

    private static async Task RunAsync(ProcessStartInfo psi, long duration, IProgress<double>? progress, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Unable to start FFmpeg.");
        using var registration = cancellation.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancellation) is { } line)
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us))
                    progress?.Report(Math.Clamp(us / (duration * 1000d), 0, .99));
            await process.WaitForExitAsync(cancellation);
            var errors = await stderr;
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException("FFmpeg failed: " + errors.Trim());
        }
        catch { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } await process.WaitForExitAsync(); throw; }
    }

    // FCP 7 XML carries frame-quantized cuts and local links. Effects/transforms, opacity,
    // exact subframe timing, and independent embedded-audio routing are not represented.
    private static async Task WriteXmlAsync(TimelineDocument document, TimelineTrack[] tracks, TimelineClip[] clips,
        Dictionary<MediaAsset, string> paths, string output, CancellationToken cancellation)
    {
        static long Frame(long ms) => (long)Math.Round(ms * 30d / 1000, MidpointRounding.AwayFromZero);
        static XElement Rate() => new("rate", new XElement("timebase", 30), new XElement("ntsc", "FALSE"));
        XElement MakeTrack(TimelineTrack track, bool embedded = false) => new("track",
            clips.Where(c => document.TrackFor(c) == track.Id && (track.Kind == MediaKind.Video && !embedded || c.Audible))
                .OrderBy(c => c.StartMs).Select(c =>
                new XElement("clipitem", new XAttribute("id", "clip-" + c.Id.ToString("N") + (embedded ? "-audio" : "")),
                    new XElement("name", c.Asset.Name), Rate(), new XElement("duration", Frame(c.Asset.DurationMs)),
                    new XElement("start", Frame(c.StartMs)), new XElement("end", Frame(c.EndMs)),
                    new XElement("in", Frame(c.InMs)), new XElement("out", Frame(c.InMs + c.LengthMs)),
                    new XElement("file", new XAttribute("id", "file-" + c.Id.ToString("N") + (embedded ? "-audio" : "")),
                        new XElement("name", c.Asset.Name), new XElement("pathurl", new Uri(paths[c.Asset]).AbsoluteUri), Rate(),
                        new XElement("duration", Frame(c.Asset.IsStill ? Math.Max(c.Asset.DurationMs, c.InMs + c.LengthMs) : c.Asset.DurationMs)),
                        new XElement("media", c.Asset.Kind == MediaKind.Video ? new XElement("video") : null,
                            c.Asset.HasAudio ? new XElement("audio") : null)),
                    new XElement("sourcetrack", new XElement("mediatype", embedded || c.Asset.Kind == MediaKind.Audio ? "audio" : "video"), new XElement("trackindex", 1)))));
        var videoTracks = tracks.Where(t => t.Kind == MediaKind.Video).OrderBy(t => t.Order).ThenBy(t => t.Id).ToArray();
        var audioTracks = tracks.Where(t => t.Kind == MediaKind.Audio).OrderBy(t => t.Order).ThenBy(t => t.Id).ToArray();
        var xml = new XDocument(new XDeclaration("1.0", "utf-8", null), new XDocumentType("xmeml", null, null, null),
            new XElement("xmeml", new XAttribute("version", "4"), new XElement("sequence", new XAttribute("id", "sequence-1"),
                new XElement("name", "Animastory"), Rate(), new XElement("duration", Frame(document.DurationMs)),
                new XElement("media", new XElement("video", new XElement("format", new XElement("samplecharacteristics", Rate(), new XElement("width", 1280), new XElement("height", 720))), videoTracks.Select(t => MakeTrack(t))),
                    new XElement("audio", audioTracks.Select(t => MakeTrack(t)), videoTracks.Select(t => MakeTrack(t, true)))))));
        await using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
        await xml.SaveAsync(stream, SaveOptions.None, cancellation);
    }
}
