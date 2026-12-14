using System.Diagnostics;
using System.Reflection;
using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--child") return Run(args[1], args.Skip(2).FirstOrDefault());
        var temp = System.IO.Directory.CreateTempSubdirectory("animastory-interaction-");
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable.");
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--child");
            start.ArgumentList.Add(temp.FullName);
            if (args.Length > 0) start.ArgumentList.Add(args[0]);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Failed to start isolated test.");
            var output = child.StandardOutput.ReadToEndAsync();
            var error = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(120000))
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
                Console.Error.WriteLine("Interaction test timed out after 120 seconds.");
            }
            Console.Write(output.GetAwaiter().GetResult());
            var diagnostics = error.GetAwaiter().GetResult();
            Console.Error.Write(diagnostics);
            if (args.FirstOrDefault() == "RealVlcFrames" &&
                (diagnostics.Contains("get_buffer() failed", StringComparison.OrdinalIgnoreCase) ||
                 diagnostics.Contains("get_buffer failed", StringComparison.OrdinalIgnoreCase)))
            {
                Console.Error.WriteLine("LibVLC decoder buffer allocation failed.");
                return 1;
            }
            return child.ExitCode;
        }
        finally { temp.Delete(recursive: true); }
    }

    private static int Run(string directory, string? filter)
    {
        Harness.Directory = directory;
        Environment.SetEnvironmentVariable("ANIMASTORY_TEST_ROOT", Path.Combine(directory, "appdata"));
        foreach (var name in new[] { "ANIMASTORY_PROFILE", "ANIMASTORY_PROJECT", "ANIMASTORY_TEST_LINK", "ANIMASTORY_URL", "ANIMASTORY_TOKEN" })
            Environment.SetEnvironmentVariable(name, null);
        EditorApp.UseEditorFonts(AppBuilder.Configure<EditorApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false
        })).SetupWithoutStarting();
        var scenarios = typeof(Scenarios).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.GetParameters().Length == 0 && m.ReturnType == typeof(void) &&
                (filter is null ? m.IsPublic : m.Name == filter && (m.IsPublic || m.Name is "RealVlcFrames" or "RealNarration")))
            .OrderBy(m => m.Name).ToArray();
        if (scenarios.Length == 0) throw new InvalidOperationException("No matching scenarios.");
        foreach (var scenario in scenarios)
        {
            var watch = Stopwatch.StartNew();
            try { scenario.Invoke(null, null); }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
            Console.WriteLine($"PASS {scenario.Name}: {watch.Elapsed.TotalMilliseconds:F0} ms");
        }
        return 0;
    }
}

internal static class Harness
{
    public static string Directory { get; set; } = "";
    public static Window Show(Control content, double width = 1000, double height = 700)
    {
        var window = new Window { Width = width, Height = height, Content = content, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        window.UpdateLayout();
        Pump();
        return window;
    }
    public static void Pump() => Dispatcher.UIThread.RunJobs();
    public static void RunFor(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var timeout = new System.Threading.Timer(_ =>
            Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame);
    }
    public static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    public static void Wait(Task task)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("UI operation timed out.");
            Pump();
            Thread.Sleep(2);
        }
        task.GetAwaiter().GetResult();
        Pump();
    }
}

internal static partial class Scenarios { }

internal sealed class FakeBackend : IMediaBackend
{
    public bool SupportsVideoComposition => true;
    public IMediaTransport CreateTransport(bool video) => new FakeTransport();
    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
    public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) => throw new NotSupportedException();
}

internal sealed class FakeTransport : IMediaTransport
{
    public Control? Surface => null;
    public long? PlaybackPositionMs => null;
    public event Action<string>? Failed { add { } remove { } }
    public void Open(string path, long positionMs, bool playing) { }
    public void Seek(long positionMs) { }
    public void SetPlaying(bool playing) { }
    public void Clear() { }
    public void Dispose() { }
}
