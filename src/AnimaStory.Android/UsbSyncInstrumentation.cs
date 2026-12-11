#if DEBUG
using Android.App;
using Android.OS;
using Android.Runtime;

namespace AnimaStory.Mobile;

[Instrumentation(Name = "net.vertoker.animastory.UsbSync", TargetPackage = "net.vertoker.animastory")]
public sealed class UsbSyncInstrumentation : Instrumentation
{
    private string? project;

    public UsbSyncInstrumentation() { }

    public UsbSyncInstrumentation(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    public override void OnCreate(Bundle? arguments)
    {
        base.OnCreate(arguments);
        project = arguments?.GetString("project");
        Start();
    }

    public override void OnStart()
    {
        var result = new Bundle();
        try
        {
            RunAsync().GetAwaiter().GetResult();
            result.PutString("stream", "Android and Windows exchanged edits and retained the clip.\n");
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
        await using var connection = await ProjectConnection.OpenAsync("http://127.0.0.1:5089", project, token, cancel);
        while (!connection.Shared.IsSynced) await Task.Delay(60, cancel);

        connection.Project.Append("\nAndroid_USB");
        connection.Project.AttachUnique("Network target", "岸.png");
        while (!connection.Project.Script.Contains("Windows_CLI", StringComparison.Ordinal))
            await Task.Delay(60, cancel);

        if (connection.Project.Clips().SingleOrDefault()?.Quote != "Network target")
            throw new InvalidOperationException("The shared clip did not retain its text.");
    }
}
#endif
