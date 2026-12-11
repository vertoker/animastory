using System.Net;
using System.Net.WebSockets;
using AnimaStory;

var address = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5089";
var token = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN") ?? throw new InvalidOperationException("Set ANIMASTORY_TOKEN.");
var command = args.Length > 0 ? args[0] : "sync";
var project = args.Length > 1 ? args[1] : "smoke-" + Guid.NewGuid().ToString("N");
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(command == "usb-project" ? 110 : 45));
var cancellation = deadline.Token;
const string Script = "# Animatic\n\n**Lighthouse** — за́мок · مرحبا · नमस्ते · 日本語 · 🎬\n";
const string Clip = "Lighthouse sketch.png";

if (command == "usb-project")
{
    var file = args.Length > 2 ? args[2] : throw new ArgumentException("Supply the video fixture path.");
    var directory = Directory.CreateTempSubdirectory();
    var actor = new ProjectActor("usb-windows", "Windows editor", "Windows");
    try
    {
        string videoHash;
        await using (var offline = await ProjectConnection.OpenLocalAsync(project, directory.FullName, cancellation))
        {
            await offline.Session.SetActorAsync(actor, cancellation);
            offline.Project.Append("# Windows offline\n\nLighthouse\n");
            offline.Project.AttachUnique("Lighthouse", "Windows video");
            await using var input = File.OpenRead(file);
            var imported = await offline.Timeline!.ImportAsync(input, "Windows video.mp4",
                (_, _) => Task.FromResult(new MediaInfo(MediaKind.Video, 6000, true)), cancellation);
            videoHash = imported.Asset.Sha256!;
            Check(await offline.Timeline.EditAsync(timeline => timeline.TrimEnd(imported.Id, 4300), cancellation, "Trimmed clip end"), "Trim Windows clip offline");
        }

        await using var linked = await ProjectConnection.OpenAsync(address, project, token, cancellation, workspaceDirectory: directory.FullName);
        var timeline = linked.Timeline!;
        await linked.Session.SetActorAsync(actor, cancellation);
        await linked.Session.SetActivityAsync("Timeline");
        await Until(() => linked.Session.Participants.Any(person => person is { Name: "Android editor", Device: "Android", Activity: "Script", IsLocal: false }));
        await linked.Shared.Sync!.InvokeAsync(() => linked.Project.Append("\nWindows live edit"), cancellation);
        await Until(() => timeline.Snapshot().Clips.Any(clip => clip.Asset.Sha256 == videoHash && clip.LengthMs == 2600) &&
            timeline.Assets().Any(asset => asset.Kind == MediaKind.Audio && timeline.HasAsset(asset)));
        var audio = timeline.Snapshot().Clips.Single(clip => clip.Asset.Kind == MediaKind.Audio);
        Check(audio.Asset.Name == "Android 音声.wav" && audio.StartMs == 700 && audio.InMs == 700, "Android offline audio trim");
        await using var downloaded = File.OpenRead(timeline.AssetPath(audio.Asset));
        Check(Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(downloaded, cancellation)) == audio.Asset.Sha256,
            "Android WAV SHA-256");
        while (!await linked.Shared.Sync!.InvokeAsync(() => linked.Project.Script.Contains("Android reconnect", StringComparison.Ordinal), cancellation))
            await Task.Delay(65, cancellation);
        await Until(() => linked.Session.Actions.Any(entry => entry.Actor.Name == "Android editor" && entry.Action == "Trimmed clip end") &&
            linked.Session.Actions.Any(entry => entry.Actor.Name == "Windows editor" && entry.Action == "Imported media"));
        await linked.Shared.Sync!.InvokeAsync(() =>
        {
            Check(linked.Project.Clips().Single().Quote == "Lighthouse", "Script link after project sync");
            Check(linked.Project.Script.Contains("Android live edit", StringComparison.Ordinal) &&
                linked.Project.Script.Contains("Windows live edit", StringComparison.Ordinal), "Both online script edits");
            linked.Project.Append("\nWindows acknowledged project");
        }, cancellation);
        Console.WriteLine("Windows received the WAV, offline trims and shared script. Windows also saw Android in the active session and the history.");
        while (!await linked.Shared.Sync.InvokeAsync(() => linked.Project.Script.Contains("Android verified media", StringComparison.Ordinal), cancellation))
            await Task.Delay(65, cancellation);
        return;
    }
    finally { directory.Delete(recursive: true); }
}

if (command == "offline-link")
{
    var workspace = Directory.CreateTempSubdirectory();
    try
    {
        await using (var local = await ProjectConnection.OpenLocalAsync(project, workspace.FullName, cancellation))
        {
            local.Project.Append(Script);
            local.Project.AttachUnique("Lighthouse", Clip);
        }
        await using (var linked = await ProjectConnection.OpenAsync(address, project, token, cancellation, workspaceDirectory: workspace.FullName))
        {
            await using var observer = await ProjectConnection.OpenAsync(address, project, token, cancellation);
            await Until(() => observer.Shared.IsSynced && observer.Project.Script == Script &&
                observer.Project.Clips().SingleOrDefault()?.Name == Clip);
            observer.Project.Append("\nRemote note");
            await Until(() => linked.Project.Script.EndsWith("Remote note", StringComparison.Ordinal));
        }
        await using (var offline = await ProjectConnection.OpenLocalAsync(project, workspace.FullName, cancellation))
        {
            Check(offline.Project.Script == Script + "\nRemote note", "Remote edit saved for offline use");
            offline.Project.Append("\nOffline note");
        }
        await using var relinked = await ProjectConnection.OpenAsync(address, project, token, cancellation, workspaceDirectory: workspace.FullName);
        await using var remote = await ProjectConnection.OpenAsync(address, project, token, cancellation);
        await Until(() => remote.Project.Script == Script + "\nRemote note\nOffline note");
        Console.WriteLine("A local project linked, retained its clip, reopened offline, and published its offline edit after linking again.");
        return;
    }
    finally { workspace.Delete(recursive: true); }
}

if (command == "sync")
{
    using var denied = new ClientWebSocket();
    denied.Options.CollectHttpResponseDetails = true;
    var socketUri = new UriBuilder(address) { Scheme = address.StartsWith("https:", StringComparison.Ordinal) ? "wss" : "ws", Path = "/ws/" + project };
    try
    {
        await denied.ConnectAsync(socketUri.Uri, cancellation);
        throw new InvalidOperationException("Unauthenticated WebSocket accepted.");
    }
    catch (WebSocketException) when (denied.HttpStatusCode == HttpStatusCode.Unauthorized)
    {
        Console.WriteLine("Unauthorized WebSocket rejected.");
    }
}

await using var first = await ProjectConnection.OpenAsync(address, project, token, cancellation);
await Until(() => first.Shared.IsSynced);
if (command == "read")
{
    Check(first.Project.Script.Contains("First ") && first.Project.Script.Contains(" Second"), "Saved text after restart");
    Check(first.Project.Clips().Single().Quote == "Lighthouse", "Saved anchor after restart");
    Console.WriteLine("Server restart preserved the shared document and clip.");
    return;
}

if (command == "watch")
{
    var phrase = args.Length > 2 ? args[2] : throw new ArgumentException("Supply expected phone text.");
    await first.Session.SetActorAsync(ProjectActor.Default, cancellation);
    await first.Session.SetActivityAsync("Script");
    while (!await first.Shared.Sync!.InvokeAsync(() => first.Project.Script.Contains(phrase, StringComparison.Ordinal), cancellation))
        await Task.Delay(65, cancellation);
    Console.WriteLine("Phone edit received: " + phrase);
    return;
}

if (command == "add")
{
    var phrase = args.Length > 2 ? args[2] : throw new ArgumentException("Supply desktop text.");
    first.Project.Edit(first.Project.Script.Length, 0, phrase);
    await Task.Delay(350, cancellation);
    Console.WriteLine("Desktop edit sent: " + phrase);
    return;
}

Check(first.Project.Script == "", "Use a fresh test project");
first.Project.Edit(0, 0, Script);
first.Project.Attach(Script.IndexOf("Lighthouse", StringComparison.Ordinal), "Lighthouse".Length, Clip);
if (command == "seed")
{
    await Task.Delay(500, cancellation);
    Console.WriteLine("Seeded " + project);
    return;
}

await using var second = await ProjectConnection.OpenAsync(address, project, token, cancellation);
await Until(() => second.Shared.IsSynced && second.Project.Script == Script
    && second.Project.Clips().SingleOrDefault()?.Name == Clip);

await second.Shared.DisconnectAsync(cancellation);
first.Project.Edit(0, 0, "First ");
second.Project.Edit(second.Project.Script.Length, 0, " Second");
await second.Shared.ConnectAsync(cancellation);
await Until(() => first.Project.Script == "First " + Script + " Second"
    && second.Project.Script == first.Project.Script
    && second.Project.Clips().SingleOrDefault()?.Quote == "Lighthouse");

await Task.WhenAll(
    Task.Run(() => first.Project.Edit(0, 0, "A"), cancellation),
    Task.Run(() => second.Project.Edit(0, 0, "B"), cancellation));
await Until(() => first.Project.Script == second.Project.Script
    && (first.Project.Script.StartsWith("AB") || first.Project.Script.StartsWith("BA")));
Console.WriteLine("Two authenticated clients merged online and offline edits, preserved Unicode and retained the clip.");
Console.WriteLine("Project: " + project);

async Task Until(Func<bool> ready)
{
    while (!ready())
        await Task.Delay(65, cancellation);
}

static void Check(bool success, string label)
{
    if (!success) throw new InvalidOperationException(label);
}
