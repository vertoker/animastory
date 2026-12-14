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
        var paths = document.Clips.Select(c => c.Asset).Distinct().ToDictionary(a => a, a => Path.GetFullPath(resolve(a)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (paths.Values.Any(p => string.Equals(p, target, comparison))) throw new IOException("The destination is a source media file.");
        var tracks = document.Tracks.Where(t => !t.Disabled && (trackId is null || t.Id == trackId)).ToArray();
        var selected = document.Clips.Where(c => tracks.Any(t => t.Id == document.TrackFor(c))).ToArray();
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
                await RenderAsync(document.DurationMs, tracks, selected, paths, temporary, kind, progress, cancellation);
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
            progress?.Report(1);
        }
        finally { File.Delete(temporary); }
    }

    private static async Task RenderAsync(long duration, TimelineTrack[] tracks, TimelineClip[] clips,
        Dictionary<MediaAsset, string> paths, string output, ExportKind kind, IProgress<double>? progress, CancellationToken cancellation)
    {
        var video = kind is ExportKind.Movie or ExportKind.SilentVideo;
        var audio = kind is ExportKind.Movie or ExportKind.Audio;
        var ordered = tracks.OrderBy(t => t.Order).ThenBy(t => t.Id)
            .SelectMany(t => clips.Where(c => (c.TrackId == Guid.Empty ? (c.Asset.Kind == MediaKind.Video ? TimelineDocument.MainVideo.Id : TimelineDocument.MainAudio.Id) : c.TrackId) == t.Id).OrderBy(c => c.StartMs)).ToArray();
        var inputs = ordered.Where(c => (video && c.Asset.Kind == MediaKind.Video) || (audio && c.Asset.HasAudio)).ToArray();
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        void Add(params string[] args) { foreach (var arg in args) psi.ArgumentList.Add(arg); }
        Add("-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-filter_complex_threads", "1");
        foreach (var clip in inputs)
        {
            if (clip.Asset.IsStill) Add("-loop", "1", "-framerate", "30");
            Add("-i", paths[clip.Asset]);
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
                filters.Add($"[{i}:v]trim=start={(c.Asset.IsStill ? "0" : Seconds(c.InMs))}:duration={Seconds(c.LengthMs)},setpts=PTS-STARTPTS+{Seconds(c.StartMs)}/TB,scale=w='trunc(min(1280/iw,720/ih)*iw*{N(v.Scale)}/2)*2':h='trunc(min(1280/iw,720/ih)*ih*{N(v.Scale)}/2)*2',setsar=1,format=rgba,colorchannelmixer=aa={N(v.Opacity)}[v{layer}]");
                filters.Add($"[base{layer}][v{layer}]overlay=x='(W-w)/2+{N(v.X)}*W':y='(H-h)/2+{N(v.Y)}*H':eof_action=pass:repeatlast=0:enable='gte(t,{Seconds(c.StartMs)})*lt(t,{Seconds(c.EndMs)})'[base{layer + 1}]");
                layer++;
            }
            filters.Add($"[base{layer}]format=yuv420p[vout]");
        }
        if (audio)
        {
            var labels = new List<string>();
            for (var i = 0; i < inputs.Length; i++)
            {
                var c = inputs[i]; if (!c.Asset.HasAudio) continue;
                filters.Add($"[{i}:a]atrim=start={Seconds(c.InMs)}:duration={Seconds(c.LengthMs)},asetpts=PTS-STARTPTS,aresample=48000,adelay={c.StartMs}:all=1[a{i}]");
                labels.Add($"[a{i}]");
            }
            filters.Add($"anullsrc=r=48000:cl=stereo,atrim=duration={Seconds(duration)}[silence]");
            filters.Add($"[silence]{string.Concat(labels)}amix=inputs={labels.Count + 1}:duration=first:normalize=0,atrim=duration={Seconds(duration)}[aout]");
        }
        Add("-filter_complex", string.Join(';', filters));
        if (video) Add("-map", "[vout]", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-r", "30");
        if (audio) Add("-map", "[aout]", "-c:a", kind == ExportKind.Audio ? "pcm_s16le" : "aac");
        Add("-t", Seconds(duration), "-progress", "pipe:1", "-f", kind == ExportKind.Audio ? "wav" : "mp4", output);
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
            clips.Where(c => document.TrackFor(c) == track.Id && (!embedded || c.Asset.HasAudio)).OrderBy(c => c.StartMs).Select(c =>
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


