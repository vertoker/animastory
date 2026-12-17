using System.Diagnostics;
using System.Xml.Linq;
using Animastory;

public sealed class TimelineExportTests
{
    [Fact]
    public void SuggestedNameUsesProjectTitleAndAvoidsOccupiedPaths()
    {
        var directory = Directory.CreateTempSubdirectory("animastory-export-defaults-");
        try
        {
            Assert.Equal("Квадратные уравнения.mp4", TimelineEditor.DefaultExportName("Квадратные уравнения.MP4", "mp4", directory.FullName));
            File.WriteAllText(Path.Combine(directory.FullName, "Квадратные уравнения.mp4"), "existing export");
            directory.CreateSubdirectory("Квадратные уравнения (2).mp4");
            Assert.Equal("Квадратные уравнения (3).mp4", TimelineEditor.DefaultExportName("Квадратные уравнения", "mp4", directory.FullName));
            Assert.Equal("Квадратные уравнения.wav", TimelineEditor.DefaultExportName("Квадратные уравнения", "wav", directory.FullName));
            Assert.Equal("A-B-C.xml", TimelineEditor.DefaultExportName("A:B/C", "xml", directory.FullName));
            Assert.Equal("_CON.demo.mp4", TimelineEditor.DefaultExportName("CON.demo", "mp4", directory.FullName));
            Assert.Equal("Animastory.mp4", TimelineEditor.DefaultExportName(" ... ", "mp4", directory.FullName));
        }
        finally { directory.Delete(recursive: true); }
    }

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
    public async Task MutedClipKeepsVideoAndExcludesOnlyItsOwnAudio()
    {
        var directory = Directory.CreateTempSubdirectory("animastory-audio-mute-");
        string FilePath(string name) => Path.Combine(directory.FullName, name);
        try
        {
            await Run("-f", "lavfi", "-i", "color=red:s=320x240:r=30:d=2",
                "-f", "lavfi", "-i", "sine=frequency=660:duration=2", "-c:v", "libx264",
                "-pix_fmt", "yuv420p", "-c:a", "aac", FilePath("shot.mp4"));
            await Run("-f", "lavfi", "-i", "sine=frequency=220:duration=1", FilePath("voice.wav"));
            var doc = new TimelineDocument();
            var shot = doc.Append(new MediaAsset("shot.mp4", "Shot", MediaKind.Video, 2000, true));
            doc.Insert(new MediaAsset("voice.wav", "Narration", MediaKind.Audio, 1000, true), TimelineDocument.MainAudio.Id, 1000);
            Assert.True(doc.SetAudioMuted(shot.Id, true));
            doc.Save(FilePath("timeline.json"));
            doc = TimelineDocument.Load(FilePath("timeline.json"));
            Assert.True(doc.FindClip(shot.Id)!.AudioMuted);

            var movie = FilePath("muted.mp4");
            await TimelineExport.WriteAsync(doc, asset => FilePath(asset.FileName), movie, ExportKind.Movie, null, null, default);
            var picture = await Run("-ss", "0.4", "-i", movie, "-vf", "scale=1:1", "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.True(picture[0] > 150 && picture[1] < 10 && picture[2] < 10);
            var silence = await Run("-ss", "0.4", "-i", movie, "-t", "0.2", "-f", "s16le", "pipe:1");
            var narration = await Run("-ss", "1.4", "-i", movie, "-t", "0.2", "-f", "s16le", "pipe:1");
            Assert.NotEmpty(silence);
            Assert.DoesNotContain(silence, value => value != 0);
            Assert.Contains(narration, value => value != 0);

            var xml = FilePath("muted.xml");
            await TimelineExport.WriteAsync(doc, asset => FilePath(asset.FileName), xml, ExportKind.Interchange, null, null, default);
            var media = XDocument.Load(xml).Root!.Element("sequence")!.Element("media")!;
            Assert.Equal("Shot", (string?)media.Element("video")!.Descendants("clipitem").Single().Element("name"));
            Assert.Equal("Narration", (string?)media.Element("audio")!.Descendants("clipitem").Single().Element("name"));
        }
        finally { directory.Delete(recursive: true); }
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
            doc.SetAppearance(sc.Id, new ClipAppearance(.5, 0, 0, .5, 90, .25));
            await TimelineExport.WriteAsync(doc, Resolve, solo, ExportKind.SilentVideo, upper.Id, null, default);
            var soloFrame = await Run("-ss", "1.2", "-i", solo, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.True(soloFrame[pixel + 2] > 70 && soloFrame[pixel] < 15);
            // A centred 480 × 180 image at a quarter turn now covers 180 × 480.
            Assert.True(soloFrame[(150 * 1280 + 640) * 3 + 2] > 70);
            Assert.True(soloFrame[(360 * 1280 + 760) * 3 + 2] < 15);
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
    public async Task RenderKindsResolveOnlyMediaTheyUse()
    {
        var dir = Path.Combine(Path.GetTempPath(), "animastory-filter-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var video = Path.Combine(dir, "video.mp4");
            var audio = Path.Combine(dir, "audio.wav");
            await Run("-f", "lavfi", "-i", "color=red:s=320x240:r=30:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", video);
            await Run("-f", "lavfi", "-i", "sine=frequency=440:duration=1", audio);
            var doc = new TimelineDocument();
            var v = new MediaAsset("video.mp4", "video", MediaKind.Video, 1000, false);
            var a = new MediaAsset("audio.wav", "audio", MediaKind.Audio, 1000, true);
            doc.Append(v); doc.Append(a);
            string VideoOnly(MediaAsset asset) => asset == v ? video : throw new IOException("Unused audio resolved");
            string AudioOnly(MediaAsset asset) => asset == a ? audio : throw new IOException("Unused video resolved");
            await TimelineExport.WriteAsync(doc, VideoOnly, Path.Combine(dir, "silent.mp4"), ExportKind.SilentVideo, null, null, default);
            await TimelineExport.WriteAsync(doc, AudioOnly, Path.Combine(dir, "audio-export.wav"), ExportKind.Audio, null, null, default);
            await Assert.ThrowsAsync<IOException>(() => TimelineExport.WriteAsync(doc, VideoOnly, Path.Combine(dir, "movie.mp4"), ExportKind.Movie, null, null, default));
            await Assert.ThrowsAsync<IOException>(() => TimelineExport.WriteAsync(doc, VideoOnly, Path.Combine(dir, "project.xml"), ExportKind.Interchange, null, null, default));
            var audioDocument = new TimelineDocument(); audioDocument.Append(a);
            await TimelineExport.WriteAsync(audioDocument, AudioOnly, Path.Combine(dir, "full-audio-movie.mp4"), ExportKind.Movie, null, null, default);
            var audioMovie = Path.Combine(dir, "audio-movie.mp4");
            await TimelineExport.WriteAsync(doc, AudioOnly, audioMovie, ExportKind.Movie, TimelineDocument.MainAudio.Id, null, default);
            var frame = await Run("-ss", "0.2", "-i", audioMovie, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.All(frame, value => Assert.True(value < 10));
            var samples = await Run("-ss", "0.2", "-i", audioMovie, "-t", "0.1", "-f", "s16le", "pipe:1");
            Assert.Contains(samples, b => b != 0);
        }
        finally { Directory.Delete(dir, true); }
    }
    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public async Task DecimalCutStartsWithTheFirstFrameAndDoesNotBleedIntoTheGap()
    {
        var root = Directory.CreateTempSubdirectory("animastory-frames-");
        try
        {
            string FilePath(string name) => Path.Combine(root.FullName, name);
            await Run("-f", "lavfi", "-i", "color=red:s=64x64:r=30:d=0.1", "-threads", "1", FilePath("red.mp4"));
            await Run("-f", "lavfi", "-i", "color=blue:s=64x64:r=30:d=0.1", "-threads", "1", FilePath("blue.mp4"));
            var doc = new TimelineDocument();
            var lane = doc.Tracks[0].Id;
            var red = new MediaAsset("red.mp4", "Red", MediaKind.Video, 100, false);
            doc.Insert(red, lane, 300);
            doc.Insert(red with { FileName = "blue.mp4" }, lane, 400);
            doc.Insert(red, lane, 600);
            var movie = FilePath("movie.mp4");
            await TimelineExport.WriteAsync(doc, asset => FilePath(asset.FileName), movie, ExportKind.SilentVideo, null, null, default);
            var rgb = await Run("-i", movie, "-vf", "crop=32:32,scale=1:1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.Equal(21 * 3, rgb.Length);
            for (int n = 0; n < 21; n++)
            {
                var redExpected = n is >= 9 and < 12 or >= 18;
                var blueExpected = n is >= 12 and < 15;
                Assert.True((rgb[n * 3] > 100) == redExpected && (rgb[n * 3 + 2] > 100) == blueExpected,
                    $"Incorrect color at frame {n}: {rgb[n * 3]} {rgb[n * 3 + 2]}");
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task BatchedMoviePreservesOverlappingAudioAcrossSegmentBoundary()
    {
        var root = Directory.CreateTempSubdirectory("animastory-join-");
        try
        {
            string FilePath(string name) => Path.Combine(root.FullName, name);
            await Run("-f", "lavfi", "-i", "color=red:s=64x64:r=30:d=0.1", "-threads", "1", FilePath("red.mp4"));
            await Run("-f", "lavfi", "-i", "sine=frequency=320:duration=2.7", FilePath("tone.wav"));
            var doc = new TimelineDocument();
            doc.Append(new MediaAsset("tone.wav", "Sound", MediaKind.Audio, 2700, true));
            for (int i = 0; i < 27; i++) doc.Append(new MediaAsset("red.mp4", "Frame", MediaKind.Video, 100, false));
            var movie = FilePath("movie.mp4");
            await TimelineExport.WriteAsync(doc, asset => FilePath(asset.FileName), movie, ExportKind.Movie, null, null, default);
            var rgb = await Run("-i", movie, "-vf", "scale=1:1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            Assert.Equal(81 * 3, rgb.Length);
            for (var i = 0; i < rgb.Length; i += 3) Assert.True(rgb[i] > 45, $"Frame {i / 3} was black.");
            var sound = await Run("-ss", "2.4", "-i", movie, "-t", "0.1", "-f", "s16le", "pipe:1");
            Assert.Contains(sound, b => b != 0);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task TrimOffsetsAndUnselectedMediaAreHonored()
    {
        var dir = Path.Combine(Path.GetTempPath(), "animastory-trim-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var video = Path.Combine(dir, "changes.mp4");
            var audio = Path.Combine(dir, "changes.wav");
            await Run("-f", "lavfi", "-i", "color=red:s=320x240:r=30:d=1", "-f", "lavfi", "-i", "color=blue:s=320x240:r=30:d=1", "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0[v]", "-map", "[v]", "-c:v", "libx264", "-pix_fmt", "yuv420p", video);
            await Run("-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono:d=1", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=1", "-filter_complex", "[0:a][1:a]concat=n=2:v=0:a=1[a]", "-map", "[a]", audio);
            var doc = new TimelineDocument();
            var v = new MediaAsset("changes.mp4", "changes", MediaKind.Video, 2000, false);
            var a = new MediaAsset("changes.wav", "changes", MediaKind.Audio, 2000, true);
            var vc = doc.Append(v); doc.TrimStart(vc.Id, 1000); doc.Move(vc.Id, 0);
            var ac = doc.Append(a); doc.TrimStart(ac.Id, 1000); doc.Move(ac.Id, 0);
            var offlineTrack = doc.AddTrack(MediaKind.Video);
            var offline = new MediaAsset("offline.mp4", "offline", MediaKind.Video, 1000, false);
            doc.Insert(offline, offlineTrack.Id, 0);
            string Resolve(MediaAsset asset) => asset == offline ? throw new IOException("Offline asset must not be resolved") : Path.Combine(dir, asset.FileName);
            doc.SetDisabled(offlineTrack.Id, true);
            var target = Path.Combine(dir, "trim.mp4");
            await TimelineExport.WriteAsync(doc, Resolve, target, ExportKind.Movie, null, null, default);
            var frame = await Run("-ss", "0.2", "-i", target, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1");
            var pixel = (360 * 1280 + 640) * 3;
            Assert.True(frame[pixel + 2] > 150 && frame[pixel] < 15);
            var samples = await Run("-ss", "0.2", "-i", target, "-t", "0.1", "-f", "s16le", "pipe:1");
            Assert.Contains(samples, b => b != 0);
            doc.SetDisabled(offlineTrack.Id, false);
            var solo = Path.Combine(dir, "solo.wav");
            await TimelineExport.WriteAsync(doc, Resolve, solo, ExportKind.Audio, TimelineDocument.MainAudio.Id, null, default);
            Assert.True(File.Exists(solo));
            var original = await File.ReadAllBytesAsync(video);
            await Assert.ThrowsAsync<IOException>(() => TimelineExport.WriteAsync(doc, Resolve, video, ExportKind.SilentVideo, TimelineDocument.MainVideo.Id, null, default));
            Assert.Equal(original, await File.ReadAllBytesAsync(video));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RunningRenderCanBeCancelledAndCannotReplaceRacingDestination()
    {
        var dir = Path.Combine(Path.GetTempPath(), "animastory-cancel-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var image = Path.Combine(dir, "still.png");
            await Run("-f", "lavfi", "-i", "color=red:s=320x240", "-frames:v", "1", "-threads", "1", image);
            var doc = new TimelineDocument();
            doc.Append(new MediaAsset("still.png", "still", MediaKind.Video, 120000, false, IsStill: true));
            string Resolve(MediaAsset asset) => Path.Combine(dir, asset.FileName);
            var target = Path.Combine(dir, "cancel.mp4");
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var observed = false;
            var progress = new InlineProgress(value => { if (value > 0) { observed = true; cancel.Cancel(); } });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TimelineExport.WriteAsync(doc, Resolve, target, ExportKind.SilentVideo, null, progress, cancel.Token));
            Assert.True(observed, "FFmpeg did not report progress before cancellation.");
            Assert.False(File.Exists(target));
            Assert.Empty(Directory.GetFiles(dir, ".animastory-export-*"));
            var race = Path.Combine(dir, "race.mp4");
            var madeRace = false;
            var raceProgress = new InlineProgress(value => { if (value > 0 && !madeRace) { File.WriteAllText(race, "untouched"); madeRace = true; } });
            // A short render is sufficient to let the callback create the competing destination.
            doc.SetStillDuration(doc.Clips[0].Id, 2000);
            await Assert.ThrowsAsync<IOException>(() => TimelineExport.WriteAsync(doc, Resolve, race, ExportKind.SilentVideo, null, raceProgress, default));
            Assert.True(madeRace);
            Assert.Equal("untouched", await File.ReadAllTextAsync(race));
            Assert.Empty(Directory.GetFiles(dir, ".animastory-export-*"));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public async Task ExportLocalLessonWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("ANIMASTORY_TEST_LESSON") is not { Length: > 0 } editing) return;
        var target = Environment.GetEnvironmentVariable("ANIMASTORY_TEST_LESSON_OUTPUT")
            ?? throw new InvalidOperationException("Set ANIMASTORY_TEST_LESSON_OUTPUT to a new MP4 path.");
        Assert.False(File.Exists(target), "Lesson export already exists.");
        var doc = TimelineDocument.Load(Path.Combine(editing, "timeline.json"));
        await TimelineExport.WriteAsync(doc, a => Path.Combine(editing, "media", a.Sha256 ?? a.FileName), target, ExportKind.Movie, null, null, default);
        Assert.True(new FileInfo(target).Length > 0);
    }
}
