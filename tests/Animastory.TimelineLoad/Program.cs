using System.Diagnostics;
using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--child") return RunTest(args[1]);
        var directory = Directory.CreateTempSubdirectory("animastory-timeline-load-");
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable.");
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--child");
            start.ArgumentList.Add(directory.FullName);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Failed to start test.");
            var output = child.StandardOutput.ReadToEndAsync();
            var error = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(60000))
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
                Console.Write(output.GetAwaiter().GetResult());
                Console.Error.Write(error.GetAwaiter().GetResult());
                Console.Error.WriteLine("Timeline test timed out after 60 seconds.");
                return 1;
            }
            Console.Write(output.GetAwaiter().GetResult());
            Console.Error.Write(error.GetAwaiter().GetResult());
            return child.ExitCode;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static int RunTest(string directory)
    {
        using var stopWatchdog = new CancellationTokenSource();
        var watchdog = Task.Run(async () =>
        {
            using var process = Process.GetCurrentProcess();
            while (!stopWatchdog.IsCancellationRequested)
            {
                process.Refresh();
                if (process.WorkingSet64 > 1024L * 1024 * 1024)
                {
                    Console.Error.WriteLine("Timeline test exceeded 1 GiB of resident memory.");
                    Environment.Exit(1);
                }
                await Task.Delay(100);
            }
        });
        EditorApp.UseEditorFonts(AppBuilder.Configure<EditorApp>().UsePlatformDetect()).SetupWithoutStarting();
        ProjectConnection? connection = null;
        Window? window = null;
        TimelineEditor? editor = null;
        try
        {
            var open = ProjectConnection.OpenLocalAsync("timeline-load", directory);
            Wait(open);
            connection = open.Result;
            var timeline = connection.Timeline!;
            var asset = new MediaAsset("missing.mp4", "Missing", MediaKind.Video, 1000, false);
            var create = timeline.EditAsync(document =>
            {
                for (var index = 0; index < 500; index++) document.Append(asset);
                return true;
            }).AsTask();
            Wait(create);
            var snapshot = timeline.Snapshot();
            if (snapshot.Clips.Count != 500 || snapshot.DurationMs != 500000)
                throw new InvalidOperationException("The test project must contain 500 clips over 500 seconds.");
            editor = new TimelineEditor(new FakeBackend(), false);
            window = new Window
            {
                Width = 1280, Height = 840, ShowActivated = false, ShowInTaskbar = false
            };
            var grid = new Grid { RowDefinitions = new RowDefinitions("*,*") };
            grid.Children.Add(editor.Preview);
            Grid.SetRow(editor.Tracks, 1);
            grid.Children.Add(editor.Tracks);
            window.Content = grid;
            window.Show();
            editor.SetWorkspace(timeline);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using var process = Process.GetCurrentProcess();
            for (var pass = 1; pass <= 2; pass++)
            {
                var delays = new List<double>();
                var peak = process.WorkingSet64;
                for (var index = 0; index < 300; index++)
                {
                    var queued = Stopwatch.StartNew();
                    Dispatcher.UIThread.Post(() => delays.Add(queued.Elapsed.TotalMilliseconds), DispatcherPriority.Background);
                    var target = (index * 1371L) % 500000;
                    editor.Seek(target);
                    if (editor.Position != target)
                        throw new InvalidOperationException($"Seek did not reach {target} ms.");
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    if (index % 10 == 0)
                    {
                        process.Refresh();
                        peak = Math.Max(peak, process.WorkingSet64);
                    }
                }
                if (delays.Count != 300) throw new InvalidOperationException("UI dispatch did not complete.");
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                process.Refresh();
                delays.Sort();
                Console.WriteLine($"pass {pass}, clips {timeline.Snapshot().Clips.Count}, operations {delays.Count}, " +
                    $"dispatch p50 {delays[149]:F2} ms, p95 {delays[284]:F2} ms, max {delays[^1]:F2} ms, " +
                    $"sampled peak RSS {peak / 1048576d:F1} MiB, after GC {process.WorkingSet64 / 1048576d:F1} MiB, " +
                    $"managed {GC.GetTotalMemory(false) / 1048576d:F1} MiB");
            }
            return 0;
        }
        finally
        {
            editor?.Dispose();
            window?.Close();
            if (connection is not null) Wait(connection.DisposeAsync().AsTask());
            stopWatchdog.Cancel();
        }
    }

    private static void Wait(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
        task.GetAwaiter().GetResult();
    }

    private sealed class FakeBackend : IMediaBackend
    {
        public bool SupportsVideoComposition => true;
        public IMediaTransport CreateTransport(bool video) => new FakeTransport();
        public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation) => throw new NotSupportedException();
        public Task<MediaPreview> AnalyzeAsync(string path, MediaAsset asset, CancellationToken cancellation) => throw new NotSupportedException();
    }

    private sealed class FakeTransport : IMediaTransport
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
}
