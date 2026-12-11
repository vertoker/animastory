#if DEBUG
using Android.App;
using Android.OS;
using Android.Runtime;

namespace AnimaStory.Mobile;

[Instrumentation(Name = "net.vertoker.animastory.UsbSync", TargetPackage = "net.vertoker.animastory")]
public sealed class UsbSyncInstrumentation : Instrumentation
{
    private string? project;
    private bool fullProject;

    public UsbSyncInstrumentation() { }

    public UsbSyncInstrumentation(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    public override void OnCreate(Bundle? arguments)
    {
        base.OnCreate(arguments);
        project = arguments?.GetString("project");
        fullProject = arguments?.GetString("full") == "1";
        Start();
    }

    public override void OnStart()
    {
        var result = new Bundle();
        try
        {
            RunAsync().GetAwaiter().GetResult();
            result.PutString("stream", fullProject ? "Android verified the complete workspace and decoded the downloaded video.\n" :
                "Android and Windows exchanged edits and retained the clip.\n");
            Finish(Result.Ok, result);
        }
        catch (Exception error)
        {
            result.PutString("stream", error.Message + "\n");
            Finish(Result.Canceled, result);
        }
    }

    private async Task RunAsync()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var directory = TargetContext?.FilesDir?.AbsolutePath ?? throw new InvalidOperationException("App storage unavailable.");
        var file = Path.Combine(directory, "usb-smoke-token");
        var token = (await File.ReadAllTextAsync(file)).Trim();
        File.Delete(file);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var cancel = timeout.Token;
        if (fullProject)
        {
            await VerifyProjectAsync(project, directory, token, cancel);
            return;
        }
        await using var connection = await ProjectConnection.OpenAsync("http://127.0.0.1:5089", project, token, cancel);
        while (!connection.Shared.IsSynced) await Task.Delay(60, cancel);

        connection.Project.Append("\nAndroid_USB");
        connection.Project.AttachUnique("Network target", "岸.png");
        while (!connection.Project.Script.Contains("Windows_CLI", StringComparison.Ordinal))
            await Task.Delay(60, cancel);

        if (connection.Project.Clips().SingleOrDefault()?.Quote != "Network target")
            throw new InvalidOperationException("The shared clip did not retain its text.");
    }

    private static async Task VerifyProjectAsync(string id, string directory, string token, CancellationToken cancel)
    {
        var workspace = Path.Combine(directory, "AnimaStory", "workspaces", id);
        var fixture = Path.Combine(directory, "usb-project-audio.wav");
        var backend = new AndroidMediaBackend();
        await using (var offline = await ProjectConnection.OpenLocalAsync(id, workspace, cancel))
        {
            offline.Project.Append("\nAndroid on a local project\n");
            await using var audio = File.OpenRead(fixture);
            var clip = await offline.Timeline!.ImportAsync(audio, "Android 音声.wav", backend.ProbeAsync, cancel);
            if (!await offline.Timeline.EditAsync(timeline => timeline.TrimStart(clip.Id, 700), cancel))
                throw new InvalidOperationException("Could not trim the offline audio clip.");
        }

        await using var linked = await ProjectConnection.OpenAsync("http://127.0.0.1:5089", id, token, cancel, workspaceDirectory: workspace);
        var timeline = linked.Timeline!;
        TimelineClip? video;
        do
        {
            await Task.Delay(100, cancel);
            video = timeline.Snapshot().Clips.FirstOrDefault(clip => clip.Asset.Kind == MediaKind.Video && timeline.HasAsset(clip.Asset));
        } while (video is null);
        if (video.LengthMs != 4300 || await backend.ProbeAsync(timeline.AssetPath(video.Asset), cancel) is not { Kind: MediaKind.Video, HasAudio: true })
            throw new InvalidOperationException("The Windows video or trim did not arrive.");
        using (var preview = await backend.AnalyzeAsync(timeline.AssetPath(video.Asset), video.Asset, cancel))
        {
            if (preview.Frames.Count == 0 || !preview.Peaks.Any(peak => peak > 0))
                throw new InvalidOperationException("The downloaded video has no decoded preview data.");
        }

        await linked.Shared.DisconnectAsync(cancel);
        if (!await timeline.EditAsync(edit => edit.TrimEnd(video.Id, 2600), cancel))
            throw new InvalidOperationException("Could not trim the downloaded clip offline.");
        await linked.Shared.Sync!.InvokeAsync(() => linked.Project.Append("\nAndroid reconnect"), cancel);
        await linked.Shared.ConnectAsync(cancel);
        var script = await linked.Shared.Sync.InvokeAsync(() => linked.Project.Script, cancel);
        while (!script.Contains("Windows acknowledged project", StringComparison.Ordinal))
        {
            await Task.Delay(100, cancel);
            script = await linked.Shared.Sync.InvokeAsync(() => linked.Project.Script, cancel);
        }
        await linked.Shared.Sync.InvokeAsync(() => linked.Project.Append("\nAndroid verified media"), cancel);
        await linked.Shared.FlushAsync();
        await Task.Delay(350, cancel);
    }
}
#endif
