using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly ComboBox exportFormat = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox exportTracks = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock exportStatus = EditorTheme.Label("");
    private readonly TextBlock exportSummary = EditorTheme.Label("");
    private readonly Button exportStart = EditorStrings.Button("Export file…", primary: true);
    private readonly Button exportCancel = EditorStrings.Button("Cancel");
    private readonly ProgressBar exportProgress = new() { Maximum = 1, Height = 4, IsVisible = false };
    private CancellationTokenSource? activeExport;
    internal string? ExportProjectName { get; set; }
    private sealed record TrackChoice(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private Control BuildExportPanel()
    {
        exportFormat.ItemsSource = new[] { "MP4 · H.264 + AAC", "MP4 · H.264", "WAV · PCM 48 kHz", "XML · Final Cut Pro 7" };
        exportFormat.SelectedIndex = 0;
        exportFormat.SelectionChanged += (_, _) => UpdateExportTracks();
        exportStart.Click += async (_, _) => await ExportAsync();
        exportCancel.Click += (_, _) => activeExport?.Cancel();
        exportCancel.IsVisible = false;
        exportStatus.TextWrapping = TextWrapping.Wrap;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { exportStart, exportCancel } };
        var content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 8, Children =
            {
                EditorStrings.Title("Export", 20), exportSummary,
                EditorStrings.Label("Format"), exportFormat,
                EditorStrings.Label("Tracks"), exportTracks, actions, exportProgress, exportStatus
            }
        };
        return EditorTheme.Card(EditorTheme.DialogScroll(content), radius: 0);
    }

    private void UpdateExportTracks()
    {
        if (activeExport is not null || exportFormat.SelectedIndex < 0) return;
        var previous = (exportTracks.SelectedItem as TrackChoice)?.Id;
        var kind = (ExportKind)exportFormat.SelectedIndex;
        var options = new List<TrackChoice> { new(null, EditorStrings.Get("All enabled tracks")) };
        foreach (var t in document.Tracks.Where(t => !t.Disabled && document.HasClips(t.Id)))
        {
            if (kind == ExportKind.Audio && !document.Clips.Any(c => document.TrackFor(c) == t.Id && c.Asset.HasAudio)) continue;
            if (kind == ExportKind.SilentVideo && t.Kind != MediaKind.Video) continue;
            options.Add(new TrackChoice(t.Id, TrackLabel(t)));
        }
        exportTracks.ItemsSource = options;
        exportTracks.SelectedItem = options.FirstOrDefault(x => x.Id == previous) ?? options[0];
        exportStart.IsEnabled = options.Count > 1;
        exportSummary.Text = TimelineSurface.FormatTime(document.DurationMs) + "   ·   " + (kind switch
        {
            ExportKind.Audio => EditorStrings.Get("Audio only"),
            ExportKind.SilentVideo => EditorStrings.Get("Video only"),
            ExportKind.Interchange => EditorStrings.Get("Cuts and local media paths"),
            _ => "1280 × 720 · 30 FPS"
        });
    }

    private async Task ExportAsync()
    {
        if (workspace is not { } source || activeExport is not null ||
            TopLevel.GetTopLevel(ExportPanel)?.StorageProvider is not { CanSave: true } picker) return;
        var kind = (ExportKind)exportFormat.SelectedIndex;
        var trackId = (exportTracks.SelectedItem as TrackChoice)?.Id;
        var extension = kind switch { ExportKind.Audio => "wav", ExportKind.Interchange => "xml", _ => "mp4" };
        using var job = CancellationTokenSource.CreateLinkedTokenSource(workspaceLifetime.Token);
        activeExport = job;
        exportStart.IsEnabled = exportFormat.IsEnabled = exportTracks.IsEnabled = false;
        exportStatus.Text = "";
        try
        {
            using var folder = OperatingSystem.IsAndroid() ? null : await GetExportFolderAsync(picker);
            var fileName = DefaultExportName(ExportProjectName, extension, folder?.TryGetLocalPath());
            using var target = await picker.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = EditorStrings.Get("Export file…"), SuggestedFileName = fileName,
                SuggestedStartLocation = folder, ShowOverwritePrompt = false,
                DefaultExtension = extension, FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }]
            });
            job.Token.ThrowIfCancellationRequested();
            if (target is null) return;
            var path = target.TryGetLocalPath();
            if (path is null || !Path.GetExtension(path).Equals("." + extension, StringComparison.OrdinalIgnoreCase))
                throw new IOException(EditorStrings.Format("Choose a local .{0} file", extension));
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException(EditorStrings.Get("Choose a new file name"));
            await FlushAppearancesAsync();
            job.Token.ThrowIfCancellationRequested();
            var snapshot = source.Snapshot();
            exportProgress.Value = 0;
            exportProgress.IsVisible = exportCancel.IsVisible = true;
            exportStatus.Text = Path.GetFileName(path);
            var progress = new Progress<double>(p =>
            {
                if (activeExport != job || job.IsCancellationRequested) return;
                exportProgress.Value = p;
                exportStatus.Text = $"{p:P0}  ·  {Path.GetFileName(path)}";
            });
            await Task.Run(() => TimelineExport.WriteAsync(snapshot, source.AssetPath, path, kind, trackId, progress, job.Token), job.Token);
            if (workspace == source) exportStatus.Text = EditorStrings.Format("Saved to {0}", path);
        }
        catch (OperationCanceledException) { if (workspace == source) exportStatus.Text = EditorStrings.Get("Export canceled"); }
        catch (Exception ex) { if (workspace == source) exportStatus.Text = ex.Message; }
        finally
        {
            activeExport = null;
            exportProgress.IsVisible = exportCancel.IsVisible = false;
            exportFormat.IsEnabled = exportTracks.IsEnabled = true;
            UpdateExportTracks();
        }
    }

    private static async Task<IStorageFolder?> GetExportFolderAsync(IStorageProvider picker)
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(videos)) return await picker.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);
        var exports = Path.Combine(videos, EditorApp.ProductName);
        try { Directory.CreateDirectory(exports); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return await picker.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);
        }
        return await picker.TryGetFolderFromPathAsync(exports);
    }

    internal static string DefaultExportName(string? projectName, string extension, string? directory)
    {
        const string invalid = "<>:\"/\\|?*";
        var name = new string((projectName ?? "").Select(character =>
            char.IsControl(character) || invalid.Contains(character) ? '-' : character).ToArray()).Trim().TrimEnd('.', ' ');
        var suffix = "." + extension;
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^suffix.Length].TrimEnd('.', ' ');
        if (name.Length == 0) name = EditorApp.ProductName;
        if (ProjectMetadataStore.IsReservedFileStem(name)) name = "_" + name;

        var candidate = name + suffix;
        if (directory is null) return candidate;
        for (int number = 2; Path.Exists(Path.Combine(directory, candidate)); number++)
            candidate = $"{name} ({number}){suffix}";
        return candidate;
    }
}
