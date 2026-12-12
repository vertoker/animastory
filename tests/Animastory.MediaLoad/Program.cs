using System.Diagnostics;
using System.Security.Cryptography;
using Animastory;

// Uploading excerpts always requires the explicit --upload-test-excerpts option.
var localOnly = args is ["--generate-test-excerpts", _];
var source = args is ["--generate-test-excerpts" or "--upload-test-excerpts", var media] ? Path.GetFullPath(media) : null;
if (source is not null && !File.Exists(source)) throw new FileNotFoundException("Source media not found.", source);
if (args.Length != 0 && source is null && args is not ["--layout", _, _] && args is not ["--edit" or "--edit-long", _, _, _])
    throw new ArgumentException("Use no arguments, --upload-test-excerpts <local-media>, or --generate-test-excerpts <local-media>.");
var token = localOnly ? null : Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN") ?? throw new InvalidOperationException("Set ANIMASTORY_TOKEN.");
var url = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "https://animastory.vertoker.net";
if (args is ["--layout", var layoutProject, var layoutDirectory])
{
    CheckLoadProject(layoutProject);
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
    await using var connection = await ProjectConnection.OpenAsync(url, layoutProject, token!, timeout.Token, workspaceDirectory: layoutDirectory);
    while (!connection.Shared.IsSynced || connection.Timeline!.Snapshot().Clips.Count != 360) await Task.Delay(250, timeout.Token);
    var changed = await connection.Timeline!.EditAsync(d =>
    {
        var lanes = d.Tracks.Where(t => t.Kind == MediaKind.Video).OrderBy(t => t.Order).ToArray();
        var count = 0;
        foreach (var clip in d.Clips.Where(c => c.TrackId == lanes[1].Id || c.TrackId == lanes[2].Id).ToArray())
        {
            if (!d.SetAppearance(clip.Id, new ClipAppearance(.35, clip.TrackId == lanes[1].Id ? -.28 : .28, 0, 1))) throw new InvalidOperationException("Appearance update failed.");
            count++;
        }
        return count;
    }, timeout.Token, "Adjusted load fixture layout");
    if (changed != 120) throw new InvalidOperationException("Expected 120 picture-in-picture clips.");
    await connection.Shared.FlushAsync();
    await Task.Delay(1500, timeout.Token);
    Console.WriteLine("Updated 120 picture-in-picture clips.");
    return;
}
if (args is ["--edit" or "--edit-long", var editProject, var editDirectory, var marker])
{
    CheckLoadProject(editProject);
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    await using var edit = await ProjectConnection.OpenAsync(url, editProject, token!, timeout.Token, workspaceDirectory: editDirectory);
    while (!edit.Shared.IsSynced || edit.Timeline!.Snapshot().Clips.Count != 360) await Task.Delay(250, timeout.Token);
    Console.WriteLine("Observer ready.");
    while (!File.Exists(marker)) await Task.Delay(100, timeout.Token);
    var start = DateTimeOffset.Parse(await File.ReadAllTextAsync(marker, timeout.Token), System.Globalization.CultureInfo.InvariantCulture);
    await DelayUntil(start.AddSeconds(12));
    await edit.Shared.Sync!.InvokeAsync(() => edit.Project.Append("\nLoad run edit " + start.ToString("O")), timeout.Token);
    Console.WriteLine("Script edit sent at " + DateTimeOffset.UtcNow.ToString("O"));
    await DelayUntil(start.AddSeconds(25));
    var target = edit.Timeline!.Snapshot().Clips.First(c => c.Asset.Kind == MediaKind.Video && c.StartMs >= 80000);
    await edit.Timeline.EditAsync(d => d.SetAppearance(target.Id, target.Visual with { X = target.Visual.X == .12 ? .13 : .12 }), timeout.Token, "Load run transform");
    Console.WriteLine("Transform edit sent at " + DateTimeOffset.UtcNow.ToString("O") + ", clip " + target.Id);
    if (args[0] == "--edit-long")
    {
        await DelayUntil(start.AddSeconds(60));
        await edit.Shared.Sync!.InvokeAsync(() => edit.Project.Append("\nLong load midpoint " + start.ToString("O")), timeout.Token);
        Console.WriteLine("Midpoint edit sent at " + DateTimeOffset.UtcNow.ToString("O"));
    }
    await edit.Shared.FlushAsync();
    await Task.Delay(1500, timeout.Token);
    return;
    async Task DelayUntil(DateTimeOffset when)
    {
        var delay = when - DateTimeOffset.UtcNow;
        if (delay > TimeSpan.Zero) await Task.Delay(delay, timeout.Token);
    }
}
var project = "load-" + Guid.NewGuid().ToString("N")[..12];
var root = Path.Combine(Path.GetTempPath(), "animastory-load-" + project);
var fixtures = Directory.CreateDirectory(Path.Combine(root, "fixtures"));
var workspace = Directory.CreateDirectory(Path.Combine(root, "workspace"));
var observerDirectory = Directory.CreateDirectory(Path.Combine(root, "observer"));
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(20));
var cancel = deadline.Token;
Console.WriteLine(localOnly ? $"Local excerpts: {fixtures.FullName}" : $"Project: {project}\nWorkspace: {workspace.FullName}");
var backendType = System.Reflection.Assembly.Load("Animastory").GetType("Animastory.DesktopMediaBackend", throwOnError: true)!;
var backend = (IMediaBackend)Activator.CreateInstance(backendType, nonPublic: true)!;
var timer = Stopwatch.StartNew();
var fileCount = source is null ? 24 : 6;
for (var i = 0; i < fileCount / 2; i++)
{
    var file = Path.Combine(fixtures.FullName, $"video-{i:D2}.mp4");
    if (source is not null)
    {
        var start = (11 + i * 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Run("ffmpeg", ["-v", "error", "-y", "-ss", start, "-i", source, "-t", "3", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "23", "-c:a", "aac", "-b:a", "96k", file]);
        file = Path.Combine(fixtures.FullName, $"audio-{i:D2}.wav");
        await Run("ffmpeg", ["-v", "error", "-y", "-ss", start, "-i", source, "-t", "3", "-vn", "-c:a", "pcm_s16le", file]);
        continue;
    }
    await Run("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=size=1280x720:rate=30:duration=3,drawtext=text='Source {i:D2}  %{{pts\\:hms}}':x=40:y=40:fontsize=36:fontcolor=white:box=1:boxcolor=black@0.7", "-f", "lavfi", "-i", $"sine=frequency={330 + i * 19}:duration=3", "-filter:a", "volume=0.02", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "29", "-c:a", "aac", "-b:a", "48k", "-shortest", file]);
    file = Path.Combine(fixtures.FullName, $"audio-{i:D2}.wav");
    await Run("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", $"sine=frequency={220 + i * 17}:duration=3", "-filter:a", "volume=0.02", "-c:a", "pcm_s16le", file]);
}
var size = fixtures.EnumerateFiles().Sum(f => f.Length);
if (size > 150L * 1024 * 1024) throw new InvalidOperationException("Fixtures exceed the 150 MiB limit.");
Console.WriteLine($"Generated {fileCount} files, {size / 1048576d:F1} MiB in {timer.Elapsed}.");
if (source is not null)
{
    var hashes = new HashSet<string>(StringComparer.Ordinal);
    foreach (var file in fixtures.EnumerateFiles())
    {
        if ((await backend.ProbeAsync(file.FullName, cancel)).DurationMs < 2900)
            throw new InvalidOperationException("Source must contain at least 20 seconds of video and audio.");
        await using var stream = file.OpenRead();
        if (!hashes.Add(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel))))
            throw new InvalidOperationException("The six excerpts must have distinct content.");
    }
}
if (localOnly) return;
await using (var local = await ProjectConnection.OpenLocalAsync(project, workspace.FullName, cancel))
{
    var timeline = local.Timeline!;
    var assets = new List<MediaAsset>();
    foreach (var file in fixtures.EnumerateFiles().OrderBy(f => f.Name, StringComparer.Ordinal))
    {
        await using var input = file.OpenRead();
        var clip = await timeline.ImportAsync(input, file.Name, backend.ProbeAsync, cancel);
        assets.Add(clip.Asset);
    }
    await timeline.EditAsync(document =>
    {
        foreach (var clip in document.Clips.ToArray()) document.Remove(clip.Id);
        var videos = assets.Where(a => a.Kind == MediaKind.Video).ToArray();
        var audios = assets.Where(a => a.Kind == MediaKind.Audio).ToArray();
        var videoTracks = new[] { document.Tracks.Single(t => t.Kind == MediaKind.Video), document.AddTrack(MediaKind.Video), document.AddTrack(MediaKind.Video) };
        var audioTracks = new[] { document.Tracks.Single(t => t.Kind == MediaKind.Audio), document.AddTrack(MediaKind.Audio), document.AddTrack(MediaKind.Audio) };
        for (var lane = 0; lane < 3; lane++)
        for (var index = 0; index < 60; index++)
        {
            var start = index * 2000L;
            var v = document.Insert(videos[(index + lane * 4) % videos.Length], videoTracks[lane].Id, start);
            if (!document.TrimEnd(v.Id, start + 2000)) throw new InvalidOperationException("Video trim failed.");
            if (lane > 0 && !document.SetAppearance(v.Id, new ClipAppearance(.35, lane == 1 ? -.28 : .28, 0, 1))) throw new InvalidOperationException("Appearance failed.");
            var a = document.Insert(audios[(index + lane * 4) % audios.Length], audioTracks[lane].Id, start);
            if (!document.TrimEnd(a.Id, start + 2000)) throw new InvalidOperationException("Audio trim failed.");
        }
        return true;
    }, cancel, "Created media load fixture");
    if (timeline.Snapshot().Clips.Count != 360) throw new InvalidOperationException("Expected 360 clips.");
}
await using var linked = await ProjectConnection.OpenAsync(url, project, token!, cancel, workspaceDirectory: workspace.FullName);
await using var observer = await ProjectConnection.OpenAsync(url, project, token!, cancel, workspaceDirectory: observerDirectory.FullName);
while (!observer.Shared.IsSynced || observer.Timeline!.Snapshot().Clips.Count != 360 || observer.Timeline.Assets().Count != fileCount || observer.Timeline.Assets().Any(a => !observer.Timeline.HasAsset(a)))
{
    await Task.Delay(500, cancel);
}
foreach (var asset in observer.Timeline!.Assets())
{
    await using var stream = File.OpenRead(observer.Timeline.AssetPath(asset));
    if (Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel)) != asset.Sha256) throw new InvalidOperationException("Media hash mismatch: " + asset.Name);
}
Console.WriteLine($"Observer verified 360 clips, {fileCount} files and all SHA-256 hashes in {timer.Elapsed}.");

async Task Run(string executable, string[] arguments)
{
    var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + executable);
    var errors = process.StandardError.ReadToEndAsync(cancel);
    await process.WaitForExitAsync(cancel);
    if (process.ExitCode != 0) throw new InvalidOperationException(await errors);
}

static void CheckLoadProject(string id)
{
    if (id.Length != 17 || !id.StartsWith("load-", StringComparison.Ordinal) || !id[5..].All(char.IsAsciiHexDigit))
        throw new ArgumentException("Only generated load project IDs are allowed.");
}
