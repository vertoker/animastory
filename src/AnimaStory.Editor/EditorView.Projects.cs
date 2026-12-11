using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AnimaStory;

public sealed partial class EditorView
{
    private readonly DispatcherTimer folderTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly SemaphoreSlim folderWriter = new(1, 1);
    private WorkspaceFolderLink? folderLink;
    private int folderChanged;
    private readonly Avalonia.Controls.TextBlock storageNotice = EditorTheme.Label("");

    internal IReadOnlyList<(string Id, string? Folder)> LocalProjects()
    {
        if (!Directory.Exists(WorkspaceRoot)) return [];
        return Directory.EnumerateDirectories(WorkspaceRoot)
            .Select(path => (Path: path, Id: Path.GetFileName(path)))
            .Where(item => IsProjectId(item.Id))
            .OrderBy(item => item.Id, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => (item.Id, WorkspaceFolders.ReadLink(item.Path)?.Label)).ToArray();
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
        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.FirstOrDefault();
    }

    internal async Task PickExistingProjectAsync()
    {
        using var folder = await PickProjectFolderAsync("Open an AnimaStory project folder");
        if (folder is null) return;
        var id = await WorkspaceFolders.IdentifyAsync(folder, lifetime.Token);
        var link = await WorkspaceFolders.LocateAsync(folder, null);
        await OpenFromProjectsAsync(id, folder, link);
    }

    internal async Task CreateProjectAsync(string id, IStorageFolder? parent)
    {
        ProjectConnection.ValidateProjectId(id);
        if (Directory.Exists(Path.Combine(WorkspaceRoot, id))) throw new IOException("A project with this ID already exists on this device.");
        if (parent is null)
        {
            await OpenFromProjectsAsync(id);
            return;
        }
        var link = await WorkspaceFolders.LocateAsync(parent, id);
        using var folder = await CreateChildAsync(parent, id);
        await OpenFromProjectsAsync(id);
        await SetFolderAsync(folder, link);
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
            await WorkspaceFolders.SaveAsync(folder, id, source, lifetime.Token);
            WorkspaceFolders.Remember(Path.Combine(WorkspaceRoot, id), link);
            folderLink = link;
            storageNotice.Text = link.Label;
        }
        finally { folderWriter.Release(); }
    }

    internal async Task OpenFromProjectsAsync(string id, IStorageFolder? restore = null, WorkspaceFolderLink? link = null)
    {
        ProjectConnection.ValidateProjectId(id);
        projectId.Text = id;
        await OpenWorkspaceAsync(linkServer: false, restore, link);
        if (currentId != id || connection is null)
            throw new InvalidOperationException(status.Text ?? "Could not open the project.");
    }

    private async Task ShowProjectsAsync()
    {
        if (switching) return;
        switching = true;
        string? message = null;
        try { await ReleaseReplicaAsync(); }
        catch (Exception error) { message = error.Message; }
        finally
        {
            workspaceRoot.IsVisible = false;
            ClosePane();
            currentId = null;
            projects.IsVisible = true;
            projects.Refresh(message);
            switching = false;
        }
    }

    private void WorkspaceChanged() => Interlocked.Exchange(ref folderChanged, 1);

    private async Task FlushFolderAsync(ProjectConnection source, string id, WorkspaceFolderLink? link, bool force)
    {
        if (link is null || host is null) return;
        if (!force && Interlocked.Exchange(ref folderChanged, 0) == 0) return;
        await folderWriter.WaitAsync();
        try
        {
            if (!force && source != connection) return;
            using var folder = await WorkspaceFolders.ResolveAsync(host.StorageProvider, link);
            await WorkspaceFolders.SaveAsync(folder, id, source, CancellationToken.None);
            storageNotice.Text = link.Label;
        }
        catch (Exception error)
        {
            Interlocked.Exchange(ref folderChanged, 1);
            storageNotice.Text = $"Saved on this device · {error.Message}";
        }
        finally { folderWriter.Release(); }
    }

    private async void OnFolderTimer(object? sender, EventArgs args)
    {
        if (switching || folderWriter.CurrentCount == 0 || connection is not { } current || currentId is not { } id) return;
        await FlushFolderAsync(current, id, folderLink, force: false);
    }
}
