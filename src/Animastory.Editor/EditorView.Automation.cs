namespace Animastory;

public sealed partial class EditorView
{
    public async Task<object?> RunAutomationAsync(EditorCommand command, CancellationToken cancellation)
    {
        if (switching || lifetime.IsCancellationRequested)
            throw new InvalidOperationException("The editor is switching or closing its workspace.");
        if (command.Action == "open")
        {
            if (IsOpeningProject) throw new InvalidOperationException("The editor is switching its workspace.");
            var id = Required(command.Project, "project");
            ProjectConnection.ValidateProjectId(id);
            if (string.Equals(currentId, id, StringComparison.Ordinal)) return await ReadAutomationStateAsync(cancellation);
            await OpenFromProjectsAsync(id, cancellation: cancellation);
            if (!string.Equals(currentId, id, StringComparison.Ordinal))
                throw new InvalidOperationException(status.Text ?? "Could not open the project.");
            return await ReadAutomationStateAsync(cancellation);
        }
        var current = connection ?? throw new InvalidOperationException("The editor is opening its workspace.");
        if (command.Action != "state" && !string.Equals(currentId, command.Project, StringComparison.Ordinal))
            throw new InvalidOperationException("The active project changed. Read editor state before sending an edit.");

        cancellation.ThrowIfCancellationRequested();
        switch (command.Action)
        {
            case "link_server":
                if (!await OpenWorkspaceAsync(linkServer: true, requestedId: currentId, cancellation: cancellation))
                    throw new InvalidOperationException(status.Text ?? "Could not link the project.");
                break;
            case "state":
                return await ReadAutomationStateAsync(cancellation);
            case "workspace":
                SelectWorkspace(Choice<WorkspaceSection>(command.Value));
                break;
            case "append":
            case "replace":
            case "link":
                await WithProjectAsync(current, () =>
                {
                    switch (command.Action)
                    {
                        case "append": current.Project.Append(Required(command.Text, "text")); break;
                        case "replace": current.Project.ReplaceUnique(Required(command.Value, "exact text"), command.Text ?? ""); break;
                        case "link": current.Project.AttachUnique(Required(command.Value, "exact text"), Required(command.Text, "clip name")); break;
                    }
                    return true;
                }, cancellation);
                RefreshDocument();
                SelectWorkspace(WorkspaceSection.Script);
                break;
            case "seek":
                SelectWorkspace(WorkspaceSection.Video);
                timeline.Seek(command.TimeMs is >= 0 ? command.TimeMs.Value : throw new ArgumentOutOfRangeException(nameof(command.TimeMs)));
                break;
            case "playback":
                SelectWorkspace(WorkspaceSection.Video);
                timeline.SetPlayback(command.Playing ?? throw new ArgumentException("Supply the playback state."));
                break;
            case "add_track":
                SelectWorkspace(WorkspaceSection.Video);
                return await timeline.AddTrackAsync(Choice<MediaKind>(command.Value));
            case "import":
                var path = Required(command.Value, "media path");
                if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute local media path.");
                if (command.TimeMs is not null && command.Track is null)
                    throw new ArgumentException("Choose a track when specifying a start time.");
                await using (var stream = File.OpenRead(path))
                {
                    SelectWorkspace(WorkspaceSection.Video);
                    return await timeline.ImportAsync(stream, Path.GetFileName(path), command.Track, command.TimeMs);
                }
            case "place":
                var asset = current.Timeline?.Assets().SingleOrDefault(asset => asset.FileName == command.Value)
                    ?? throw new ArgumentException("Read editor state for an imported media ID.");
                SelectWorkspace(WorkspaceSection.Video);
                return await timeline.PlaceAssetAsync(asset, RequiredTrack(command.Track), command.TimeMs ?? timeline.Position);
            case "move":
                SelectWorkspace(WorkspaceSection.Video);
                await timeline.MoveClipAsync(command.Clip ?? throw new ArgumentException("Supply a clip ID."),
                    RequiredTrack(command.Track), command.TimeMs ?? timeline.Position);
                break;
            default:
                throw new ArgumentException("Unknown editor action.");
        }
        return await ReadAutomationStateAsync(cancellation);
    }

    private async Task<object> ReadAutomationStateAsync(CancellationToken cancellation)
    {
        var current = connection ?? throw new InvalidOperationException("The editor is opening its workspace.");
        var project = currentId;
        var text = await WithProjectAsync(current, () => new { script = current.Project.Script, links = current.Project.Clips() }, cancellation);
        var snapshot = current.Timeline?.Snapshot() ?? new TimelineDocument();
        return new
        {
            project,
            workspace = section.ToString(),
            dirty = HasUnsavedChanges,
            linked = current.Server is not null,
            synced = current.Shared.Sync is not null && current.Shared.IsSynced,
            connectedParticipants = current.Shared.Sync is not null && current.Shared.IsSynced
                ? current.Session.Participants.Count : 0,
            positionMs = timeline.Position,
            playing = timeline.IsPlaying,
            text.script,
            text.links,
            tracks = snapshot.Tracks.Select(track => new { track.Id, kind = track.Kind.ToString(), track.Order }),
            clips = snapshot.Clips.Select(clip => new
            {
                clip.Id, trackId = snapshot.TrackFor(clip), assetId = clip.Asset.FileName,
                name = clip.Asset.Name, clip.StartMs, clip.InMs, clip.LengthMs, audioMuted = clip.AudioMuted, appearance = clip.Visual
            }),
            media = current.Timeline?.Assets().Select(asset => new
            {
                id = asset.FileName, asset.Name, kind = asset.Kind.ToString(), asset.DurationMs,
                available = current.Timeline.HasAsset(asset)
            })
        };
    }

    private static async ValueTask<T> WithProjectAsync<T>(ProjectConnection source, Func<T> action, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return source.Shared.Sync is { } sync ? await sync.InvokeAsync(action, cancellation) : action();
    }

    private static string Required(string? value, string name) =>
        !string.IsNullOrEmpty(value) ? value : throw new ArgumentException($"Supply {name}.");

    private static T Choice<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var choice) && Enum.IsDefined(choice)
            ? choice : throw new ArgumentException($"Choose one of: {string.Join(", ", Enum.GetNames<T>())}.");

    private static Guid RequiredTrack(Guid? track) =>
        track ?? throw new ArgumentException("Read editor state for a track ID.");
}
