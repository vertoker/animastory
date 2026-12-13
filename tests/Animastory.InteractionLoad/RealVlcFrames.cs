using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Animastory;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using LibVLCSharp.Shared;

internal static partial class Scenarios
{
    // Explicit invocation only. This exercises the real video callback and rendered surface.
    private static void RealVlcFrames()
    {
        var libvlc = Environment.GetEnvironmentVariable("ANIMASTORY_VLC_DIR");
        if (string.IsNullOrEmpty(libvlc) || !Path.IsPathFullyQualified(libvlc) || !File.Exists(Path.Combine(libvlc, "libvlc.dll")))
            throw new InvalidOperationException("Set ANIMASTORY_VLC_DIR to the absolute native LibVLC directory.");
        Core.Initialize(libvlc);
        var timerTicks = 0;
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        timer.Tick += (_, _) => timerTicks++;
        timer.Start();
        Harness.RunFor(250);
        timer.Stop();
        Console.WriteLine($"Dispatcher timer ticks during pump: {timerTicks}.");
        Harness.Check(timerTicks > 0, "Dispatcher timers did not advance during the test pump.");
        var file = Path.Combine(Harness.Directory, "real-vlc-fixture.mp4");
        RunFfmpeg(["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x192:rate=30:duration=3",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "90", "-bf", "3", "-pix_fmt", "yuv420p", file]);
        var all = RunFfmpeg(["-v", "error", "-i", file, "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        var bytesPerFrame = 320 * 192 * 4;
        Harness.Check(all.Length == bytesPerFrame * 90, "Reference decoder did not produce 90 frames.");
        ReadOnlySpan<byte> Reference(int frame) => all.AsSpan(Math.Clamp(frame, 0, 89) * bytesPerFrame, bytesPerFrame);
        var negative = Difference(Reference(0), Reference(88));
        Console.WriteLine($"VLC negative control frame 0 vs 88: {negative:F2}.");
        Harness.Check(negative >= 15, "Fixture cannot distinguish distant frames at the chosen threshold.");
        var negativeMiddle = Difference(Reference(49), Reference(88));
        Console.WriteLine($"VLC negative control frame 49 vs 88: {negativeMiddle:F2}.");
        Harness.Check(negativeMiddle >= 15, "Fixture cannot distinguish middle and end frames at the chosen threshold.");
        using var backend = new DesktopMediaBackend();
        using var transport = backend.CreateTransport(true);
        var surface = (VlcVideoSurface)transport.Surface!;
        var window = Harness.Show(surface, 320, 192);
        string? failure = null;
        var frames = 0;
        var mismatches = 0;
        surface.FramePresented += () => frames++;
        transport.Failed += message => failure = message;
        try
        {
            transport.Open(file, 0, false);
            Until(() => frames > 0, 10000);
            foreach (var target in new[] { 400L, 1400L, 2400L, 2923L, 1400L, 400L })
            {
                for (var n = 0; n < 24; n++) transport.Seek((n * 1801L + target * 3) % 2900);
                transport.Seek(target);
                foreach (var delay in new[] { 500, 2000 })
                {
                    Harness.RunFor(delay);
                    using var rendered = window.CaptureRenderedFrame();
                    Harness.Check(rendered is not null, "Headless preview must render a frame.");
                    Harness.Check(typeof(VlcVideoSurface).GetField("exactStill", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface) is Bitmap,
                        "Desktop FFmpeg still was not displayed after the seek burst.");
                    var actual = ReadSurface(surface);
                    var best = double.MaxValue;
                    foreach (var delta in new[] { -33, 0, 33 })
                    {
                        var reference = Reference((int)Math.Round((target + delta) * 30d / 1000));
                        best = Math.Min(best, Difference(actual, reference));
                    }
                    Console.WriteLine($"VLC target {target} ms, sampled grid mean absolute RGB error {best:F2}.");
                    var nearest = Enumerable.Range(0, 90).Select(i => (Index: i, Error: Difference(actual, Reference(i)))).MinBy(x => x.Error);
                    Console.WriteLine($"Closest reference frame {nearest.Index}, error {nearest.Error:F2}.");
                    if (best >= 15 || Math.Abs(nearest.Index - (int)Math.Round(target * 30d / 1000)) > 1)
                    {
                        mismatches++;
                        var outputDirectory = Environment.GetEnvironmentVariable("ANIMASTORY_VLC_FAILURE_DIR");
                        if (!string.IsNullOrEmpty(outputDirectory))
                        {
                            Directory.CreateDirectory(outputDirectory);
                            using var saved = File.Create(Path.Combine(outputDirectory, $"vlc-frame-{target}-{delay}-actual.png"));
                            var displayed = (Bitmap?)typeof(VlcVideoSurface).GetField("exactStill", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface)
                                ?? (Bitmap)typeof(VlcVideoSurface).GetField("bitmap", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface)!;
                            displayed.Save(saved, new PngBitmapEncoderOptions());
                            RunFfmpeg(["-v", "error", "-y", "-ss", (target / 1000d).ToString("F3", System.Globalization.CultureInfo.InvariantCulture), "-i", file, "-frames:v", "1", Path.Combine(outputDirectory, $"vlc-frame-{target}-{delay}-reference.png")]);
                        }
                    }
                    Harness.Check(failure is null, "LibVLC error: " + failure);
                }
            }
            for (var n = 0; n < 24; n++) transport.Seek((n * 83L) % 1200);
            transport.Seek(400);
            transport.SetPlaying(true);
            var beforePlaying = frames;
            Harness.RunFor(1000);
            Harness.Check(frames > beforePlaying + 3, "Playback must produce new frames after a seek burst.");
            Harness.Check(typeof(VlcVideoSurface).GetField("exactStill", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface) is null,
                "A late FFmpeg still must not cover playback.");
            transport.SetPlaying(false);
            Harness.Check(mismatches == 0, $"VLC preview mismatches: {mismatches}.");
        }
        finally { transport.Clear(); window.Close(); Harness.Pump(); }
    }

    private static byte[] ReadSurface(VlcVideoSurface surface)
    {
        var exact = (Bitmap?)typeof(VlcVideoSurface).GetField("exactStill", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface);
        if (exact is not null)
        {
            using var copy = new WriteableBitmap(exact.PixelSize, new Avalonia.Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
            using var lockedExact = copy.Lock();
            exact.CopyPixels(lockedExact);
            Harness.Check(exact.PixelSize.Width >= 320 && exact.PixelSize.Height >= 192, $"Unexpected exact frame dimensions: {exact.PixelSize}.");
            var raw = new byte[lockedExact.RowBytes * exact.PixelSize.Height];
            Marshal.Copy(lockedExact.Address, raw, 0, raw.Length);
            var exactPixels = new byte[320 * 192 * 4];
            for (var y = 0; y < 192; y++)
            for (var x = 0; x < 320; x++)
            {
                var sourceY = (int)((y + .5) * exact.PixelSize.Height / 192);
                var sourceX = (int)((x + .5) * exact.PixelSize.Width / 320);
                Array.Copy(raw, sourceY * lockedExact.RowBytes + sourceX * 4, exactPixels, (y * 320 + x) * 4, 4);
            }
            return exactPixels;
        }
        var bitmap = (WriteableBitmap?)typeof(VlcVideoSurface).GetField("bitmap", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surface)
            ?? throw new InvalidOperationException("No decoded VLC bitmap.");
        Harness.Check(bitmap.PixelSize.Width == 320 && bitmap.PixelSize.Height >= 192, $"Unexpected decoded frame dimensions: {bitmap.PixelSize}.");
        var result = new byte[320 * 192 * 4];
        using var locked = bitmap.Lock();
        for (var row = 0; row < 192; row++) Marshal.Copy(IntPtr.Add(locked.Address, row * locked.RowBytes), result, row * 320 * 4, 320 * 4);
        return result;
    }

    private static double Difference(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> reference)
    {
        long total = 0;
        var count = 0;
        for (var y = 5; y < 187; y += 7)
        for (var x = 5; x < 315; x += 7)
        for (var channel = 0; channel < 3; channel++)
        {
            var index = (y * 320 + x) * 4 + channel;
            total += Math.Abs(actual[index] - reference[index]);
            count++;
        }
        return (double)total / count;
    }

    private static byte[] RunFfmpeg(string[] args)
    {
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        var errors = process.StandardError.ReadToEndAsync();
        using var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        if (!process.WaitForExit(30000)) { process.Kill(true); throw new TimeoutException("FFmpeg timed out."); }
        if (process.ExitCode != 0) throw new InvalidOperationException(errors.GetAwaiter().GetResult());
        return output.ToArray();
    }

    private static void Until(Func<bool> ready, int timeoutMs)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("No decoded VLC frame arrived.");
            Harness.RunFor(20);
        }
    }
}
