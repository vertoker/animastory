using System.Text.Json;
using Bit.Bcrdt;

namespace Animastory;

public sealed record MediaTransferActivity(string Name, bool Uploading, string? AuthorName, string? AuthorDevice);

public sealed class WorkspaceTimeline : IAsyncDisposable
{
    private readonly BcrdtCollaborativeDocument shared;
    private readonly BcrdtMap clips;
    private readonly BcrdtMap tracks;
    private readonly BcrdtMap removed;
    private readonly BcrdtMap assets;
    private readonly string directory;
    private readonly MediaTransfer? transport;
    private readonly ProjectSession session;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly IDisposable clipObserver;
    private readonly IDisposable trackObserver;
    private readonly IDisposable removalObserver;
    private readonly IDisposable assetObserver;
    private readonly Task worker;
    private volatile string? transferStatus;
    private volatile TimelineState state;
    private readonly object projectionGate = new();
    private volatile bool editorCheckpoints;
    private volatile MediaTransferActivity? activeTransfer;

    private WorkspaceTimeline(BcrdtCollaborativeDocument shared, string directory, MediaTransfer? transport, ProjectSession session)
    {
        this.shared = shared;
        this.directory = directory;
        this.transport = transport;
        this.session = session;
        clips = shared.Crdt.GetMap("timeline-v1");
        tracks = shared.Crdt.GetMap("timeline-tracks-v1");
        removed = shared.Crdt.GetMap("timeline-removed-v1");
        assets = shared.Crdt.GetMap("media-v1");
        state = ReadState();
        clipObserver = clips.Observe((_, _) => Capture());
        trackObserver = tracks.Observe((_, _) => Capture());
        removalObserver = removed.Observe((_, _) => Capture());
        assetObserver = assets.Observe((_, _) => Capture());
        worker = Task.Run(ProcessAsync);
    }

    public event Action? Changed;
    public string? TransferStatus => transferStatus;
    public MediaTransferActivity? ActiveTransfer => activeTransfer;
    public event Action? TransferActivityChanged;
    public TimelineDocument Snapshot() => state.Timeline.Copy();
    public IReadOnlyList<MediaAsset> Assets() => state.Assets;

    // The editor controls when the full JSON projection is written. Other hosts
    // keep the original background projection, and all hosts keep syncing edits.
    internal void UseEditorCheckpoints() => editorCheckpoints = true;

    internal Task SaveProjectionAsync() => Task.Run(() =>
    {
        lock (projectionGate) state.Timeline.Save(Path.Combine(directory, "timeline.json"));
    });

    private TimelineState ReadState()
    {
        var timeline = ReadClips();
        var catalog = new Dictionary<string, MediaAsset>(StringComparer.Ordinal);
        foreach (var (key, value) in assets)
        {
            if (!MediaTransfer.IsHash(key) || value is not string json) continue;
            try
            {
                var asset = JsonSerializer.Deserialize<MediaAsset>(json, TimelineDocument.Json);
                if (asset is not null && asset.Sha256 == key && TimelineDocument.IsValid(asset)) catalog.Add(key, asset);
            }
            catch (JsonException) { }
        }
        foreach (var clip in timeline.Clips)
            catalog.TryAdd(clip.Asset.Sha256 ?? clip.Asset.FileName, clip.Asset);
        return new(timeline, catalog.Values.OrderBy(asset => asset.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    public string AssetPath(MediaAsset asset) => Path.Combine(directory, "media", asset.Sha256 ?? asset.FileName);
    public bool HasAsset(MediaAsset asset) => File.Exists(AssetPath(asset));

    internal static async Task<WorkspaceTimeline> OpenAsync(BcrdtCollaborativeDocument shared, string projectDirectory,
        MediaTransfer? transport, ProjectSession session, CancellationToken cancel)
    {
        var directory = Path.Combine(projectDirectory, "editing");
        var source = Path.Combine(directory, "timeline.json");
        var migrated = Path.Combine(directory, ".timeline-replica-v1");
        Directory.CreateDirectory(directory);
        if (!File.Exists(migrated))
        {
            var legacy = TimelineDocument.Load(source);
            var localAssets = new Dictionary<string, MediaAsset>(StringComparer.Ordinal);
            var imported = new List<TimelineClip>();
            foreach (var clip in legacy.Clips)
            {
                var asset = clip.Asset;
                var mediaDirectory = Path.Combine(directory, "media");
                var localPath = Path.Combine(mediaDirectory, asset.FileName);
                if (asset.Sha256 is null && File.Exists(localPath))
                {
                    if (!localAssets.TryGetValue(asset.FileName, out var updated))
                    {
                        var hash = await MediaTransfer.HashAsync(localPath, cancel);
                        var target = Path.Combine(mediaDirectory, hash);
                        if (!File.Exists(target)) await CopyMediaAsync(localPath, target, cancel);
                        updated = asset with { FileName = hash, Sha256 = hash };
                        localAssets.Add(asset.FileName, updated);
                    }
                    asset = updated;
                }
                imported.Add(clip with { Asset = asset });
            }
            await InvokeAsync(shared, () =>
            {
                using var change = shared.Crdt.BeginTransaction();
                var clips = shared.Crdt.GetMap("timeline-v1");
                var tracks = shared.Crdt.GetMap("timeline-tracks-v1");
                var removed = shared.Crdt.GetMap("timeline-removed-v1");
                var assets = shared.Crdt.GetMap("media-v1");
                foreach (var main in new[] { TimelineDocument.MainVideo, TimelineDocument.MainAudio })
                    if (!legacy.Tracks.Any(t => t.Id == main.Id)) removed.Set("track:" + Key(main.Id), true);
                foreach (var track in legacy.Tracks.Where(track => track.Disabled || TimelineDocument.IsAdditionalTrack(track)))
                    if (!tracks.ContainsKey(Key(track.Id))) tracks.Set(Key(track.Id), JsonSerializer.Serialize(track, TimelineDocument.Json));
                foreach (var clip in imported)
                {
                    var key = Key(clip.Id);
                    if (!clips.ContainsKey(key) && !removed.ContainsKey(key)) clips.Set(key, Serialize(clip));
                    RegisterAsset(assets, clip.Asset);
                }
                return true;
            }, cancel);
            await shared.FlushAsync();
            await File.WriteAllTextAsync(migrated, "1\n", cancel);
        }
        return await InvokeAsync(shared, () => new WorkspaceTimeline(shared, directory, transport, session), cancel);
    }

    public ValueTask<T> EditAsync<T>(Func<TimelineDocument, T> action, CancellationToken cancel = default,
        string? description = null, string? detail = null) =>
        InvokeAsync(shared, () => Edit(action, description, detail), cancel);

    private T Edit<T>(Func<TimelineDocument, T> action, string? description, string? detail)
    {
        using var transaction = shared.Crdt.BeginTransaction();
        var next = ReadClips();
        var before = next.Clips.ToDictionary(clip => clip.Id);
        var beforeTracks = next.Tracks.ToDictionary(track => track.Id);
        var result = action(next);
        var changed = false;
        foreach (var id in beforeTracks.Keys.Except(next.Tracks.Select(t => t.Id)))
        {
            removed.Set("track:" + Key(id), true);
            tracks.Delete(Key(id));
            changed = true;
        }
        foreach (var track in next.Tracks.Where(track => beforeTracks.GetValueOrDefault(track.Id) != track))
        {
            tracks.Set(Key(track.Id), JsonSerializer.Serialize(track, TimelineDocument.Json));
            changed = true;
        }
        foreach (var clip in next.Clips)
        {
            if (!before.Remove(clip.Id, out var existing) || existing != clip)
            {
                RegisterAsset(assets, clip.Asset);
                clips.Set(Key(clip.Id), Serialize(clip));
                changed = true;
                detail ??= clip.Asset.Name;
            }
        }
        foreach (var id in before.Keys)
        {
            var key = Key(id);
            removed.Set(key, true);
            clips.Delete(key);
            changed = true;
            detail ??= before[id].Asset.Name;
        }
        if (changed) session.Record(description ?? "Edited timeline", detail);
        return result;
    }

    public async Task<TimelineClip> ImportAsync(Stream input, string name, Func<string, CancellationToken, Task<MediaInfo>> probe,
        CancellationToken cancel, Guid? track = null, long? start = null, bool freeAudioTrack = false)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token);
        var cancellation = operation.Token;
        var asset = await ReadImportedAssetAsync(input, name, probe, cancellation);
        var appended = await EditAsync(timeline =>
        {
            if (freeAudioTrack && start is long time)
            {
                if (asset.Kind != MediaKind.Audio || time < 0 || time > TimelineDocument.MaxTimeMs - asset.DurationMs)
                    throw new InvalidDataException("Invalid narration duration or position.");
                var lane = timeline.Tracks.FirstOrDefault(row => row.Kind == MediaKind.Audio && !row.Disabled &&
                    timeline.TrackRange(row.Id, time, time + asset.DurationMs).IsEmpty)
                    ?? timeline.AddTrack(MediaKind.Audio);
                return timeline.Insert(asset, lane.Id, time);
            }
            return start is long at && track is Guid id ? timeline.Overwrite(asset, id, at) : timeline.Append(asset, track);
        }, cancellation, "Imported media", name);
        await shared.FlushAsync();
        return appended;
    }

    internal async Task ImportAssetAsync(Stream input, string name, Func<string, CancellationToken, Task<MediaInfo>> probe,
        CancellationToken cancel)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token);
        var asset = await ReadImportedAssetAsync(input, name, probe, operation.Token);
        var added = await InvokeAsync(shared, () =>
        {
            using var transaction = shared.Crdt.BeginTransaction();
            if (!RegisterAsset(assets, asset)) return false;
            session.Record("Imported media", name);
            return true;
        }, operation.Token);
        if (added) await shared.FlushAsync();
        else Changed?.Invoke();
    }

    private async Task<MediaAsset> ReadImportedAssetAsync(Stream input, string name,
        Func<string, CancellationToken, Task<MediaInfo>> probe, CancellationToken cancellation)
    {
        var media = Path.Combine(directory, "media");
        Directory.CreateDirectory(media);
        var extension = Path.GetExtension(name);
        if (extension.Length > 10 || extension.Skip(1).Any(ch => !char.IsAsciiLetterOrDigit(ch))) extension = "";
        var path = Path.Combine(media, ".import-" + Guid.NewGuid().ToString("N") + extension);
        try
        {
            await using (var output = File.Create(path)) await input.CopyToAsync(output, cancellation);
            var info = MediaImages.IsImageName(name)
                ? await MediaImages.ProbeAsync(path, cancellation)
                : await probe(path, cancellation);
            var hash = await MediaTransfer.HashAsync(path, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var author = session.LocalActor;
            var asset = new MediaAsset(hash, name, info.Kind, info.DurationMs, info.HasAudio, hash, author.Name, author.Device, info.IsStill);
            if (!TimelineDocument.IsValid(asset)) throw new InvalidDataException("Invalid media.");
            var target = AssetPath(asset);
            if (!File.Exists(target))
            {
                try { File.Move(path, target); }
                catch (IOException) when (File.Exists(target)) { }
            }
            return asset;
        }
        finally { File.Delete(path); }
    }

    private TimelineDocument ReadClips()
    {
        var items = new List<TimelineClip>();
        foreach (var (key, value) in clips)
        {
            if (value is not string json || removed.ContainsKey(key)) continue;
            try
            {
                var clip = JsonSerializer.Deserialize<TimelineClip>(json, TimelineDocument.Json);
                if (clip is not null && Key(clip.Id) == key && TimelineDocument.IsValid(clip)) items.Add(clip);
            }
            catch (JsonException) { }
        }
        var lanes = new List<TimelineTrack>();
        foreach (var (key, value) in tracks)
        {
            if (value is not string json) continue;
            try
            {
                var track = JsonSerializer.Deserialize<TimelineTrack>(json, TimelineDocument.Json);
                if (track is not null && Key(track.Id) == key && TimelineDocument.IsValidTrack(track)) lanes.Add(track);
            }
            catch (JsonException) { }
        }
        return TimelineDocument.Project(items, lanes, id => removed.ContainsKey("track:" + Key(id)));
    }

    private async Task ProcessAsync()
    {
        var cancel = lifetime.Token;
        var published = new HashSet<string>(StringComparer.Ordinal);
        TimelineDocument? last = null;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                var current = state;
                var snapshot = current.Timeline;
                if (!editorCheckpoints && (last is null || !last.Clips.SequenceEqual(snapshot.Clips) || !last.Tracks.SequenceEqual(snapshot.Tracks)))
                {
                    lock (projectionGate)
                        if (!editorCheckpoints) snapshot.Save(Path.Combine(directory, "timeline.json"));
                    last = snapshot;
                }

                if (transport is not null && shared.IsSynced)
                {
                    var catalog = current.Assets;
                    var pending = catalog.Where(asset => asset.Sha256 is not null &&
                        (!published.Contains(asset.Sha256) || !HasAsset(asset))).DistinctBy(asset => asset.Sha256).ToArray();
                    var failures = await TransferBatchAsync(pending.OrderByDescending(HasAsset), async asset =>
                    {
                        var wasAvailable = HasAsset(asset);
                        SetStatus(wasAvailable ? "Uploading media…" : "Downloading media…");
                        try
                        {
                            if (await transport.ExchangeAsync(asset.Sha256!, AssetPath(asset), cancel,
                                upload => SetActiveTransfer(new(asset.Name, upload, asset.AuthorName, asset.AuthorDevice))))
                            {
                                published.Add(asset.Sha256!);
                                if (!wasAvailable) Changed?.Invoke();
                            }
                        }
                        finally { SetActiveTransfer(null); }
                    }, cancel);
                    var waiting = pending.Count(asset => !HasAsset(asset));
                    SetStatus(failures.Count > 0 ? $"Sync will retry · {failures.First} ({failures.Count})" :
                        waiting > 0 ? $"Waiting for {waiting} media file(s)" :
                        catalog.Any(asset => asset.Sha256 is null) ? "Source files missing on this device" : null);
                }
                else SetStatus(shared.Sync is not null && transport is null ? "Server media support unavailable" : null);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
            catch (Exception error) when (error is IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException)
            {
                SetStatus("Sync will retry · " + error.Message);
            }

            try { await wake.WaitAsync(TimeSpan.FromSeconds(2), cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
        }
    }

    internal static async Task<(int Count, string? First)> TransferBatchAsync(
        IEnumerable<MediaAsset> assets, Func<MediaAsset, Task> exchange, CancellationToken cancel)
    {
        var count = 0;
        string? first = null;
        foreach (var asset in assets)
        {
            cancel.ThrowIfCancellationRequested();
            try { await exchange(asset); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or
                UnauthorizedAccessException or OperationCanceledException)
            {
                count++;
                first ??= asset.Name + ": " + error.Message;
                if (error is OperationCanceledException ||
                    error is HttpRequestException http && (http.StatusCode is null ||
                        (int)http.StatusCode is 401 or 403 or 429 or >= 500))
                    break;
            }
        }
        return (count, first);
    }

    private void Capture()
    {
        state = ReadState();
        try { wake.Release(); }
        catch (Exception error) when (error is SemaphoreFullException or ObjectDisposedException) { }
        Changed?.Invoke();
    }

    private void SetStatus(string? value)
    {
        if (transferStatus == value) return;
        transferStatus = value;
        Changed?.Invoke();
    }

    private void SetActiveTransfer(MediaTransferActivity? value)
    {
        activeTransfer = value;
        TransferActivityChanged?.Invoke();
    }

    private static string Key(Guid id) => id.ToString("N");
    private static ValueTask<T> InvokeAsync<T>(BcrdtCollaborativeDocument shared, Func<T> operation, CancellationToken cancel)
    {
        if (shared.Sync is { } sync) return sync.InvokeAsync(operation, cancel);
        cancel.ThrowIfCancellationRequested();
        return ValueTask.FromResult(operation());
    }
    private static string Serialize(TimelineClip clip) => JsonSerializer.Serialize(clip, TimelineDocument.Json);
    private static bool RegisterAsset(BcrdtMap catalog, MediaAsset asset)
    {
        if (asset.Sha256 is not { } hash || catalog.ContainsKey(hash)) return false;
        catalog.Set(hash, JsonSerializer.Serialize(asset, TimelineDocument.Json));
        return true;
    }

    private static async Task CopyMediaAsync(string source, string destination, CancellationToken cancel)
    {
        var partial = destination + ".migration";
        try
        {
            await using var input = File.OpenRead(source);
            await using (var output = File.Create(partial)) await input.CopyToAsync(output, cancel);
            File.Move(partial, destination);
        }
        finally { File.Delete(partial); }
    }

    public async ValueTask DisposeAsync()
    {
        await InvokeAsync(shared, () =>
        {
            clipObserver.Dispose();
        trackObserver.Dispose();
            removalObserver.Dispose();
            assetObserver.Dispose();
            return true;
        }, CancellationToken.None);
        lifetime.Cancel();
        try { await worker; }
        finally
        {
            // A final local projection catches edits made just before the workspace was closed.
            var snapshot = Snapshot();
            snapshot.Save(Path.Combine(directory, "timeline.json"));
            lifetime.Dispose();
            wake.Dispose();
        }
    }

    private sealed record TimelineState(TimelineDocument Timeline, IReadOnlyList<MediaAsset> Assets);
}
