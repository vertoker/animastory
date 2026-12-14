using System.Diagnostics;
using System.Text;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal async Task<TimelineClip> NarrateAsync(string text)
    {
        var source = workspace ?? throw new InvalidOperationException("Open a workspace first.");
        var cancellation = workspaceLifetime.Token;
        var start = position;
        var helper = Path.Combine(AppContext.BaseDirectory, "tools", "narrate.py");
        if (!File.Exists(helper)) throw new FileNotFoundException("Narration helper is missing.", helper);
        var directory = Path.Combine(Path.GetTempPath(), "animastory-narration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var input = Path.Combine(directory, "text.txt");
            var output = Path.Combine(directory, "narration.wav");
            await File.WriteAllTextAsync(input, text, new UTF8Encoding(false), cancellation);
            var python = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Animastory", "voices", "piper", "Scripts", "python.exe");
            if (!File.Exists(python)) throw new FileNotFoundException("Piper Python is missing.", python);
            var options = new ProcessStartInfo(python)
            {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8
            };
            // Isolated mode excludes the working directory and user Python paths from imports.
            options.ArgumentList.Add("-I");
            options.ArgumentList.Add("-X");
            options.ArgumentList.Add("utf8");
            options.ArgumentList.Add(helper);
            options.ArgumentList.Add(input);
            options.ArgumentList.Add(output);
            options.Environment.Remove("PYTHONPATH");
            options.Environment.Remove("PYTHONHOME");
            options.Environment["PYTHONUTF8"] = "1";
            using var process = Process.Start(options) ?? throw new InvalidOperationException("Unable to start Python.");
            var errors = process.StandardError.ReadToEndAsync(cancellation);
            var stdout = process.StandardOutput.ReadToEndAsync(cancellation);
            try { await process.WaitForExitAsync(cancellation); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                throw;
            }
            var diagnostic = await errors;
            await stdout;
            if (process.ExitCode != 0) throw new InvalidOperationException(diagnostic.Trim());
            cancellation.ThrowIfCancellationRequested();
            if (workspace != source) throw new OperationCanceledException();
            await using var audio = File.OpenRead(output);
            var fileName = $"Narration-{DateTime.UtcNow:yyyyMMdd-HHmmss}.wav";
            var clip = await source.ImportAsync(audio, fileName, backend.ProbeAsync, cancellation,
                start: start, freeAudioTrack: true);
            cancellation.ThrowIfCancellationRequested();
            if (workspace != source) throw new OperationCanceledException();
            ShowClip(clip);
            return clip;
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
