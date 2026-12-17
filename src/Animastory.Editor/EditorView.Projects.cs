using Avalonia.Platform.Storage;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly SemaphoreSlim folderWriter = new(1, 1);
    private WorkspaceFolderLink? folderLink;
    private string? projectDisplayName;
    private int folderChanged;
    private readonly Avalonia.Controls.TextBlock storageNotice = EditorTheme.Label("");

    internal IReadOnlyList<ProjectListEntry> LocalProjects()
    {
        if (!Directory.Exists(WorkspaceRoot)) return [];
        return Directory.EnumerateDirectories(WorkspaceRoot)
            .Select(path => (Path: path, Id: Path.GetFileName(path)))
            .Where(item => IsProjectId(item.Id))
            .Select(item => new ProjectListEntry(item.Id, WorkspaceFolders.ReadLink(item.Path)?.Label,
                ProjectMetadataStore.Read(item.Path, item.Id), ProjectMetadataStore.ReadLastOpened(item.Path),
                ProjectMetadataStore.ReadLastUpdated(item.Path))).ToArray();
    }

    private static bool IsProjectId(string id)
    {
        try { ProjectConnection.ValidateProjectId(id); return true; }
        catch (ArgumentException) { return false; }
    }

    internal async Task<IStorageFolder?> PickProjectFolderAsync(string title)
    {
        var provider = host?.StorageProvider;
        if (provider is not { CanPickFolder: true }) throw new InvalidOperationException("The system folder picker is unavailable.");
        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = EditorStrings.Get(title) });
        return folders.FirstOrDefault();
    }

    internal async Task PickExistingProjectAsync()
    {
        if (IsOpeningProject) return;
        var provider = host?.StorageProvider ?? throw new InvalidOperationException("The system file picker is unavailable.");
        IStorageFolder? selected = null;
        if (provider.CanOpen)
        {
            var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = EditorStrings.Get("Open project.json"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(EditorStrings.Get("Project manifest")) { Patterns = ["*.json"], MimeTypes = ["application/json"] }]
            });
            using var file = files.FirstOrDefault();
            if (file is null) return;
            if (!string.Equals(file.Name, "project.json", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Select the project's project.json file.");
            try { selected = await file.GetParentAsync(); }
            catch (Exception error) when (error is NotSupportedException or UnauthorizedAccessException or IOException) { }
        }
        selected ??= await PickProjectFolderAsync("Select the folder containing project.json");
        using (selected)
        {
            if (selected is null) return;
            WorkspaceFolderLink link;
            try { link = await WorkspaceFolders.LocateAsync(selected, null); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                using var fallback = await PickProjectFolderAsync("Select the folder containing project.json");
                if (fallback is null) return;
                var fallbackId = await WorkspaceFolders.IdentifyAsync(fallback, lifetime.Token);
                var fallbackLink = await WorkspaceFolders.LocateAsync(fallback, null);
                await OpenFromProjectsAsync(fallbackId, fallback, fallbackLink);
                return;
            }
            var id = await WorkspaceFolders.IdentifyAsync(selected, lifetime.Token);
            await OpenFromProjectsAsync(id, selected, link);
        }
    }

    internal async Task ShowProjectFolderAsync(string id)
    {
        ProjectConnection.ValidateProjectId(id);
        var topLevel = host ?? throw new InvalidOperationException("The file manager is unavailable.");
        var cache = Path.Combine(WorkspaceRoot, id);
        var link = WorkspaceFolders.ReadLink(cache);
        if (link is null && OperatingSystem.IsAndroid())
            throw new InvalidOperationException("This project is stored in the app's private storage. Save it to a shared folder to view its files.");

        using var folder = link is not null
            ? await WorkspaceFolders.ResolveAsync(topLevel.StorageProvider, link)
            : await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(cache)))
                ?? throw new IOException("The project folder could not be found.");
        if (!await topLevel.Launcher.LaunchFileAsync(folder))
            throw new InvalidOperationException("The file manager could not open this project folder on this device.");
    }

    internal async Task CreateProjectAsync(string name, IStorageFolder? parent)
    {
        if (IsOpeningProject) throw new OperationCanceledException();
        name = name.Trim();
        if (name.Length is < 1 or > 120) throw new ArgumentException("Enter a project name of up to 120 characters.");
        var id = ProjectMetadataStore.NewId(name, candidate => Directory.Exists(Path.Combine(WorkspaceRoot, candidate)));
        ProjectConnection.ValidateProjectId(id);
        if (Directory.Exists(Path.Combine(WorkspaceRoot, id))) throw new IOException("A project with this ID already exists on this device.");
        var link = parent is null ? null : await WorkspaceFolders.LocateAsync(parent, id);
        using var folder = parent is null ? null : await CreateChildAsync(parent, id);
        await OpenFromProjectsAsync(id);
        ProjectMetadataStore.Write(Path.Combine(WorkspaceRoot, id), new(name));
        UpdateProjectName(id);
        if (folder is not null && link is not null) await SetFolderAsync(folder, link);
        if (scriptMode == ScriptMode.Reading) SetScriptMode("Live Preview");
        SelectWorkspace(WorkspaceSection.Script);
        if (!compact)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (currentId == id && section == WorkspaceSection.Script && settingsScreen?.IsVisible != true)
                    RestoreWorkspaceFocus();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    internal ProjectMetadata ProjectDetails(string id) => ProjectMetadataStore.Read(Path.Combine(WorkspaceRoot, id), id);
    internal string ProjectLogoPath(string id, string logo) => Path.Combine(WorkspaceRoot, id, logo);

    internal async Task SetProjectDetailsAsync(string id, string name, bool chooseLogo)
    {
        var directory = Path.Combine(WorkspaceRoot, id);
        var old = ProjectDetails(id);
        var logo = old.Logo;
        if (chooseLogo)
        {
            var provider = host?.StorageProvider ?? throw new InvalidOperationException("The image picker is unavailable.");
            var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = EditorStrings.Get("Choose project logo"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("PNG or JPEG") { Patterns = ["*.png", "*.jpg", "*.jpeg"], MimeTypes = ["image/png", "image/jpeg"] }] });
            using var file = files.FirstOrDefault();
            if (file is null) return;
            await using var input = await file.OpenReadAsync();
            using var output = new MemoryStream();
            var buffer = new byte[16384];
            int count;
            while ((count = await input.ReadAsync(buffer, lifetime.Token)) > 0)
            {
                if (output.Length + count > ProjectMetadataStore.MaxLogoBytes) throw new InvalidDataException("Choose a PNG or JPEG under 2 MB.");
                output.Write(buffer, 0, count);
            }
            var bytes = output.ToArray();
            logo = ProjectMetadataStore.LogoName(bytes);
            await File.WriteAllBytesAsync(Path.Combine(directory, logo), bytes, lifetime.Token);
        }
        ProjectMetadataStore.Write(directory, new(name, logo));
        if (id == currentId)
        {
            UpdateProjectName(id);
            WorkspaceChanged();
            MarkProjectMetadataChange();
        }
        else if (WorkspaceFolders.ReadLink(directory) is { } link && host is not null)
        {
            using var folder = await WorkspaceFolders.ResolveAsync(host.StorageProvider, link);
            await WorkspaceFolders.SaveMetadataAsync(folder, directory, id, lifetime.Token);
        }
    }

    private void UpdateProjectName(string id)
    {
        projectDisplayName = ProjectDetails(id).Name;
        timeline.ExportProjectName = projectDisplayName;
        RefreshStatus();
    }

    private async Task SaveToFolderAsync()
    {
        var id = currentId;
        if (id is null) return;
        try
        {
            using var parent = await PickProjectFolderAsync("Choose a parent folder for this project");
            if (parent is null || id != currentId) return;
            var link = await WorkspaceFolders.LocateAsync(parent, id);
            using var folder = await CreateChildAsync(parent, id);
            await SetFolderAsync(folder, link);
        }
        catch (Exception error) when (!lifetime.IsCancellationRequested)
        {
            storageNotice.Text = error.Message;
        }
    }

    private static async Task<IStorageFolder> CreateChildAsync(IStorageFolder parent, string id)
    {
        using var existing = await parent.GetFolderAsync(id);
        if (existing is not null) throw new IOException("A folder with this project ID already exists. Use Open folder to open it.");
        return await parent.CreateFolderAsync(id) ?? throw new IOException("Could not create the project folder.");
    }

    private async Task SetFolderAsync(IStorageFolder folder, WorkspaceFolderLink link)
    {
        var source = connection ?? throw new InvalidOperationException("Open a project first.");
        var id = currentId!;
        await folderWriter.WaitAsync(lifetime.Token);
        try
        {
            await WorkspaceFolders.SaveAsync(folder, id, Path.Combine(WorkspaceRoot, id), source, lifetime.Token);
            WorkspaceFolders.Remember(Path.Combine(WorkspaceRoot, id), link);
            folderLink = link;
            storageNotice.Text = link.Label;
            RefreshStatus();
        }
        finally { folderWriter.Release(); }
    }

    internal async Task OpenFromProjectsAsync(string id, IStorageFolder? restore = null, WorkspaceFolderLink? link = null,
        CancellationToken cancellation = default)
    {
        if (IsOpeningProject) throw new OperationCanceledException();
        ProjectConnection.ValidateProjectId(id);
        if (id == currentId && connection is not null && restore is null)
        {
            ProjectMetadataStore.RecordOpen(Path.Combine(WorkspaceRoot, id));
            CloseProjects(id);
            return;
        }
        if (!await OpenWorkspaceAsync(linkServer: false, restore, link, requestedId: id, cancellation: cancellation))
            throw new InvalidOperationException(status.Text ?? "Could not open the project.");
    }

    private Task ShowProjectsAsync()
    {
        if (switching) return Task.CompletedTask;
        CloseSourcePreview();
        replacementPicker?.Cancel();
        scriptLinkReturn = null;
        workspaceRoot.IsVisible = false;
        projects.ShowList();
        projects.Focus();
        UpdatePreviewVisibility();
        return Task.CompletedTask;
    }

    internal bool HasOpenProject => connection is not null && currentId is not null;

    internal void CloseProjects(string? openedProject = null)
    {
        if (!HasOpenProject) return;
        projects.HideList(openedProject);
        workspaceRoot.IsVisible = true;
        UpdatePreviewVisibility();
        RestoreWorkspaceFocus();
    }

    private void WorkspaceChanged() => Interlocked.Exchange(ref folderChanged, 1);

    private async Task FlushFolderAsync(ProjectConnection source, string id, WorkspaceFolderLink? link, bool force)
    {
        if (link is null) return;
        if (host is null) throw new IOException("Folder access is unavailable. Select the folder again.");
        if (!force && Interlocked.Exchange(ref folderChanged, 0) == 0 &&
            (saveProgress is not { } pending || pending.Connection != source || pending.Folder >= Interlocked.Read(ref pending.Changed) &&
                pending.MetadataFolder >= Interlocked.Read(ref pending.MetadataChanged)))
            return;
        await folderWriter.WaitAsync();
        try
        {
            if (!force && source != connection) throw new InvalidOperationException("The project is no longer open.");
            var state = saveProgress;
            var revision = state?.Connection == source ? Interlocked.Read(ref state.Changed) : 0;
            var metadataRevision = state?.Connection == source ? Interlocked.Read(ref state.MetadataChanged) : 0;
            using var folder = await WorkspaceFolders.ResolveAsync(host.StorageProvider, link);
            await WorkspaceFolders.SaveAsync(folder, id, Path.Combine(WorkspaceRoot, id), source, CancellationToken.None);
            storageNotice.Text = link.Label;
            if (state is not null && saveProgress == state && state.Connection == source)
            {
                state.Folder = revision;
                state.MetadataFolder = metadataRevision;
                UpdateProjectSaveStatus();
            }
        }
        catch (Exception error)
        {
            Interlocked.Exchange(ref folderChanged, 1);
            storageNotice.Text = EditorStrings.Format("Saved on this device · {0}", EditorStrings.Get(error.Message));
            throw;
        }
        finally { folderWriter.Release(); }
    }
}
