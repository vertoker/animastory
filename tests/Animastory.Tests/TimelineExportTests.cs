using System.Diagnostics;
using System.Xml.Linq;
using Animastory;

public sealed class TimelineExportTests
{
    private static async Task<byte[]> Run(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-nostdin" }.Concat(args)) info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var errors = p.StandardError.ReadToEndAsync();
        using var data = new MemoryStream();
        await p.StandardOutput.BaseStream.CopyToAsync(data);
        await p.WaitForExitAsync();
        Assert.True(p.ExitCode == 0, await errors);
        return data.ToArray();
    }

    [Fact]
    public async Task RenderCutsLayersAudioAndInterchange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "animastory export ü " + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var video = Path.Combine(dir, "red video.mp4");
            var audio = Path.Combine(dir, "tone.wav");
            var image = Path.Combine(dir, "blue.png");
            await Run("-f", "lavfi", "-i", "color=red:s=320x240:r=30:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", video);
            await Run("-f", "lavfi", "-i", "sine=frequency=440:duration=2", audio);
            await Run("-f", "lavfi", "-i", "color=blue:s=320x240", "-frames:v", "1", "-threads", "1", image);
            var doc = new TimelineDocument();
            var v = new MediaAsset("red video.mp4", "red", MediaKind.Video, 2000, false);
            var a = new MediaAsset("tone.wav", "tone", MediaKind.Audio, 2000, true);
            var still = new MediaAsset("blue.png", "blue", MediaKind.Video, 2000, false, IsStill: true);
            var vc = doc.Append(v); doc.TrimStart(vc.Id, 500);
            var ac = doc.Append(a); doc.TrimStart(ac.Id, 500);
            var upper = doc.AddTrack(MediaKind.Video);
            var sc = doc.Insert(still, upper.Id, 1000); doc.SetStillDuration(sc.Id, 500);
            doc.SetAppearance(sc.Id, new ClipAppearance(.5, 0, 0, .5));
            string Resolve(MediaAsset asset) => Path.Combine(dir, asset.FileName);
            var movie = Path.Combine(dir, "movie ü.mp4");
            await TimelineExport.WriteAsync(doc, Resolve, movie, ExportKind.Movie, null, null, default);
            var gap = await Run("-ss", "0.2", "-i", movie, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.True(gap[0] < 10 && gap[1] < 10 && gap[2] < 10);
            var frame = await Run("-ss", "1.2", "-i", movie, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            var pixel = (360 * 1280 + 640) * 3;
            Assert.True(frame[pixel] > 70 && frame[pixel + 2] > 70, $"Pixel {frame[pixel]}, {frame[pixel + 1]}, {frame[pixel + 2]}");
            var wav = Path.Combine(dir, "mix.wav");
            await TimelineExport.WriteAsync(doc, Resolve, wav, ExportKind.Audio, null, null, default);
            var samples = await Run("-ss", "0.8", "-i", wav, "-t", "0.1", "-f", "s16le", "pipe:1");
            Assert.Contains(samples, b => b != 0);
            var solo = Path.Combine(dir, "solo.mp4");
            await TimelineExport.WriteAsync(doc, Resolve, solo, ExportKind.SilentVideo, upper.Id, null, default);
            var soloFrame = await Run("-ss", "1.2", "-i", solo, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.True(soloFrame[pixel + 2] > 70 && soloFrame[pixel] < 15);
            doc.SetDisabled(upper.Id, true);
            var disabled = Path.Combine(dir, "disabled.mp4");
            await TimelineExport.WriteAsync(doc, Resolve, disabled, ExportKind.SilentVideo, null, null, default);
            var disabledFrame = await Run("-ss", "1.2", "-i", disabled, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.True(disabledFrame[pixel] > 150 && disabledFrame[pixel + 2] < 15);
            doc.SetDisabled(upper.Id, false);
            var missing = Path.Combine(dir, "missing.mp4");
            await Assert.ThrowsAsync<FileNotFoundException>(() => TimelineExport.WriteAsync(doc, _ => missing, missing + ".out", ExportKind.Movie, null, null, default));
            Assert.False(File.Exists(missing + ".out"));
            var xml = Path.Combine(dir, "timeline.xml");
            await TimelineExport.WriteAsync(doc, Resolve, xml, ExportKind.Interchange, null, null, default);
            var parsed = XDocument.Load(xml);
            Assert.Equal("4", parsed.Root!.Attribute("version")!.Value);
            Assert.Contains("%C3%BC", parsed.Descendants("pathurl").First().Value);
            await Assert.ThrowsAsync<IOException>(() => TimelineExport.WriteAsync(doc, Resolve, video, ExportKind.Movie, null, null, default));
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TimelineExport.WriteAsync(doc, Resolve, Path.Combine(dir, "cancel.mp4"), ExportKind.Movie, null, null, cancel.Token));
            Assert.Empty(Directory.GetFiles(dir, ".animastory-export-*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportLocalLessonWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("ANIMASTORY_TEST_LESSON") != "1") return;
        var editing = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Animastory", "workspaces", "math-quadratics", "editing");
        var target = @"D:\Projects\video\math-lesson\Animastory-export.mp4";
        Assert.False(File.Exists(target), "Lesson export already exists.");
        var doc = TimelineDocument.Load(Path.Combine(editing, "timeline.json"));
        await TimelineExport.WriteAsync(doc, a => Path.Combine(editing, "media", a.Sha256 ?? a.FileName), target, ExportKind.Movie, null, null, default);
        Assert.True(new FileInfo(target).Length > 0);
    }
}


