using System.Text;
using System.Text.Json;
using Avalonia.Platform.Storage;

namespace AnimaStory;

internal sealed record WorkspaceFolderLink(string Reference, string? Child, string Label);

internal static class WorkspaceFolders
{
    private const string Manifest = "project.json";
    private const string State = "collaboration.bin";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private sealed record ProjectFolder(int Version, string Id, string[] Media);

    public static WorkspaceFolderLink? ReadLink(string cache)
    {
        var path = Path.Combine(cache, ".folder.json");
        try { return File.Exists(path) ? JsonSerializer.Deserialize<WorkspaceFolderLink>(File.ReadAllText(path), Json) : null; }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Remember(string cache, WorkspaceFolderLink link)
    {
        Directory.CreateDirectory(cache);
        var path = Path.Combine(cache, ".folder.json");
        var staged = path + ".tmp";
        File.WriteAllText(staged, JsonSerializer.Serialize(link, Json));
        File.Move(staged, path, overwrite: true);
    }

    public static async Task<WorkspaceFolderLink> LocateAsync(IStorageFolder folder, string? child)
    {
        var reference = folder.Path.IsFile ? folder.Path.AbsoluteUri :
            await folder.SaveBookmarkAsync() ?? throw new IOException("This provider cannot remember folder access.");
        return new WorkspaceFolderLink(reference, child, child is null ? folder.Name : $"{folder.Name}/{child}");
    }

    public static async Task<IStorageFolder> ResolveAsync(IStorageProvider provider, WorkspaceFolderLink link)
    {
        var root = Uri.TryCreate(link.Reference, UriKind.Absolute, out var uri) && uri.IsFile
            ? await provider.TryGetFolderFromPathAsync(uri)
            : await provider.OpenFolderBookmarkAsync(link.Reference);
        if (root is null) throw new IOException("Folder access is unavailable. Select the folder again.");
        if (link.Child is null) return root;
        using (root)
            return await root.GetFolderAsync(link.Child) ?? throw new IOException("The project folder could not be found.");
    }

    public static async Task<string> IdentifyAsync(IStorageFolder folder, CancellationToken cancellation) =>
        (await ReadManifestAsync(folder, cancellation)).Id;

    private static async Task<ProjectFolder> ReadManifestAsync(IStorageFolder folder, CancellationToken cancellation)
    {
        using var entry = await folder.GetFileAsync(Manifest)
            ?? throw new InvalidDataException("This folder does not contain an AnimaStory project.json.");
        await using var input = await entry.OpenReadAsync();
        var info = await JsonSerializer.DeserializeAsync<ProjectFolder>(input, Json, cancellation);
        if (info is not { Version: 1, Id.Length: > 0, Media: not null } || info.Media.Any(name => !MediaTransfer.IsHash(name)))
            throw new InvalidDataException("The selected folder has an unsupported project manifest.");
        ProjectConnection.ValidateProjectId(info.Id);
        return info;
    }

    public static async Task RestoreAsync(IStorageFolder folder, string id, string cache, ProjectConnection target, CancellationToken cancellation)
    {
        var info = await ReadManifestAsync(folder, cancellation);
        if (id != info.Id) throw new InvalidDataException("The selected folder belongs to a different project.");
        using (var state = await folder.GetFileAsync(State) ?? throw new InvalidDataException("The project is missing collaboration.bin."))
        await using (var input = await state.OpenReadAsync())
        {
            using var update = new MemoryStream();
            await input.CopyToAsync(update, cancellation);
            target.Shared.Crdt.ApplyUpdate(update.ToArray());
            await target.Shared.FlushAsync();
        }

        using (var metadataFile = await folder.GetFileAsync(ProjectMetadataStore.FileName))
        {
            if (metadataFile is not null)
            {
                await using var metadataInput = await metadataFile.OpenReadAsync();
                using var buffer = new MemoryStream();
                var metadataChunk = new byte[4096];
                int metadataCount;
                while ((metadataCount = await metadataInput.ReadAsync(metadataChunk, cancellation)) > 0)
                {
                    if (buffer.Length + metadataCount > 16384) throw new InvalidDataException("Project metadata is too large.");
                    buffer.Write(metadataChunk, 0, metadataCount);
                }
                ProjectMetadata? metadata;
                try { metadata = JsonSerializer.Deserialize<ProjectMetadata>(buffer.ToArray(), Json); }
                catch (JsonException) { metadata = null; }
                if (metadata is not null && !string.IsNullOrWhiteSpace(metadata.Name) && metadata.Name.Length <= 120 &&
                    metadata.Logo is null or "project-logo.png" or "project-logo.jpg")
                {
                    ProjectMetadataStore.Write(cache, metadata);
                    if (metadata.Logo is { } logo)
                    {
                        using var logoFile = await folder.GetFileAsync(logo);
                        if (logoFile is not null)
                        {
                            await using var input = await logoFile.OpenReadAsync();
                            using var image = new MemoryStream();
                            var chunk = new byte[16384];
                            int count;
                            while ((count = await input.ReadAsync(chunk, cancellation)) > 0)
                            {
                                if (image.Length + count > ProjectMetadataStore.MaxLogoBytes) throw new InvalidDataException("Project logo is too large.");
                                image.Write(chunk, 0, count);
                            }
                            var bytes = image.ToArray();
                            if (ProjectMetadataStore.LogoName(bytes) == logo)
                                await File.WriteAllBytesAsync(Path.Combine(cache, logo), bytes, cancellation);
                        }
                    }
                }
            }
        }

        if (info.Media.Length == 0) return;
        using var media = await folder.GetFolderAsync("media") ?? throw new InvalidDataException("The project is missing its media folder.");
        var destination = Path.Combine(cache, "editing", "media");
        Directory.CreateDirectory(destination);
        foreach (var name in info.Media)
        {
            var path = Path.Combine(destination, name);
            if (File.Exists(path)) continue;
            using var file = await media.GetFileAsync(name);
            if (file is null) continue;
            var staged = path + ".restore";
            try
            {
                await using (var input = await file.OpenReadAsync())
                await using (var output = File.Create(staged))
                    await input.CopyToAsync(output, cancellation);
                if (await MediaTransfer.HashAsync(staged, cancellation) != name)
                    throw new InvalidDataException("A media file in the project folder did not match its saved hash.");
                File.Move(staged, path, overwrite: true);
            }
            finally { File.Delete(staged); }
        }
    }

    public static async Task SaveAsync(IStorageFolder folder, string id, string cache, ProjectConnection source, CancellationToken cancellation)
    {
        var state = source.Shared.Sync is { } sync
            ? await sync.InvokeAsync(Read, cancellation) : Read();
        var assets = source.Timeline?.Assets().Where(asset => asset.Sha256 is not null && source.Timeline.HasAsset(asset)).ToArray() ?? [];
        if (assets.Length > 0)
        {
            using var media = await folder.GetFolderAsync("media") ?? await folder.CreateFolderAsync("media")
                ?? throw new IOException("Could not create the media folder.");
            foreach (var asset in assets)
            {
                var name = asset.Sha256!;
                var path = source.Timeline!.AssetPath(asset);
                var size = new FileInfo(path).Length;
                using var existing = await media.GetFileAsync(name);
                if (existing is not null && (await existing.GetBasicPropertiesAsync()).Size == (ulong)size) continue;
                await using var bytes = File.OpenRead(path);
                await WriteAsync(media, name, bytes, cancellation);
            }
        }
        await WriteAsync(folder, State, new MemoryStream(state.Update, writable: false), cancellation);
        await WriteAsync(folder, "script.md", new MemoryStream(Encoding.UTF8.GetBytes(state.Script), writable: false), cancellation);
        using var timeline = new MemoryStream();
        state.Timeline.Write(timeline);
        timeline.Position = 0;
        await WriteAsync(folder, "timeline.json", timeline, cancellation);
        await SaveMetadataAsync(folder, cache, id, cancellation);
        var metadata = new ProjectFolder(1, id, assets.Select(asset => asset.Sha256!).ToArray());
        await WriteAsync(folder, Manifest, new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(metadata, Json)), cancellation);
        return;

        (byte[] Update, string Script, TimelineDocument Timeline) Read() =>
            (source.Shared.Crdt.EncodeStateAsUpdate(), source.Project.Script, source.Timeline?.Snapshot() ?? new TimelineDocument());
    }

    public static async Task SaveMetadataAsync(IStorageFolder folder, string cache, string id, CancellationToken cancellation)
    {
        var path = Path.Combine(cache, ProjectMetadataStore.FileName);
        if (!File.Exists(path)) return;
        var display = ProjectMetadataStore.Read(cache, id);
        if (display.Logo is { } logo && File.Exists(Path.Combine(cache, logo)))
            await WriteAsync(folder, logo, File.OpenRead(Path.Combine(cache, logo)), cancellation);
        await WriteAsync(folder, ProjectMetadataStore.FileName, File.OpenRead(path), cancellation);
    }

    private static async Task WriteAsync(IStorageFolder folder, string name, Stream bytes, CancellationToken cancellation)
    {
        using (bytes)
        using (var file = await folder.GetFileAsync(name) ?? await folder.CreateFileAsync(name)
            ?? throw new IOException($"Could not write {name}."))
        await using (var output = await file.OpenWriteAsync())
        {
            if (output.CanSeek) output.SetLength(0);
            await bytes.CopyToAsync(output, cancellation);
        }
    }
}
