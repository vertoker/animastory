using Avalonia.Threading;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private SaveProgress? saveProgress;
    public event Action? ProjectSaveStatusChanged;

    private sealed class SaveProgress(ProjectConnection connection)
    {
        public readonly ProjectConnection Connection = connection;
        public long Changed;
        public long Local;
        public long Folder;
        public long Confirmed;
        public long MetadataChanged;
        public long MetadataSaved;
        public long MetadataFolder;
        public bool Busy;
        public DateTimeOffset RetryServerAfter;
        public DateTimeOffset LastSave = DateTimeOffset.UtcNow;
        public ProjectBackup? Previous;
    }

    private void MarkProjectChange()
    {
        if (Volatile.Read(ref saveProgress) is not { } state) return;
        Interlocked.Increment(ref state.Changed);
        Dispatcher.UIThread.Post(UpdateProjectSaveStatus);
    }

    private void MarkProjectMetadataChange()
    {
        if (Volatile.Read(ref saveProgress) is not { } state) return;
        Interlocked.Increment(ref state.MetadataChanged);
        Dispatcher.UIThread.Post(UpdateProjectSaveStatus);
    }

    private void UpdateProjectSaveStatus()
    {
        timeline.UpdateHistory(CanUndoEdit, CanRedoEdit);
        var state = saveProgress;
        var changed = state is null ? 0 : Interlocked.Read(ref state.Changed);
        var metadataChanged = state is null ? 0 : Interlocked.Read(ref state.MetadataChanged);
        var savedToDevice = state is null || state.Local >= changed && state.MetadataSaved >= metadataChanged && (folderLink is null ||
            state.Folder >= changed && state.MetadataFolder >= metadataChanged);
        var editingAppearance = state is not null && timeline.HasPendingAppearance;
        var dirty = editingAppearance || !savedToDevice || state is not null && state.Connection.Server is not null && state.Confirmed < changed;
        var label = state is not null && savedToDevice && dirty && !editingAppearance
            ? EditorStrings.Get(state.Connection.CanConfirmServerSave
                ? "Saved locally · waiting for server" : "Server confirmation unavailable")
            : EditorStrings.Get("Unsaved project changes");
        if (HasUnsavedChanges == dirty && DirtyStatusText == label) return;
        HasUnsavedChanges = dirty;
        toolbar.SetDirty(dirty, label);
        ProjectSaveStatusChanged?.Invoke();
    }

    public string DirtyStatusText => toolbar.DirtyStatusText;
    public bool HasUnsavedChanges { get; private set; }

    private async void OnSaveTimer(object? sender, EventArgs args) => await SavePendingChangesAsync();

    private async Task SaveCheckpointAsync(SaveProgress state, string id, long changed)
    {
        var directory = Path.Combine(WorkspaceRoot, id);
        var metadataRevision = Interlocked.Read(ref state.MetadataChanged);
        var next = await ProjectBackups.CaptureAsync(state.Connection, id, directory);
        if (settings.BackupsEnabled && state.Previous is { } previous &&
            (state.Local < changed || previous.Name != next.Name))
        {
            try { ProjectBackups.SavePrevious(directory, previous, settings.BackupLimit, DateTimeOffset.UtcNow); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { NotifyAction(EditorStrings.Format("Could not create project backup: {0}", error.Message), error: true); }
        }
        await ProjectSavePolicy.CheckpointAsync(
            async () =>
            {
                await state.Connection.Shared.FlushAsync();
                if (state.Connection.Timeline is { } timeline) await timeline.SaveProjectionAsync();
            },
            () => folderLink is not null ? FlushFolderAsync(state.Connection, id, folderLink, force: false) : Task.CompletedTask,
            () => { state.Previous = next; state.Local = Math.Max(state.Local, changed); state.MetadataSaved = Math.Max(state.MetadataSaved, metadataRevision); state.LastSave = DateTimeOffset.UtcNow; });
    }

    private async Task SaveBeforeReleaseAsync(SaveProgress state, string id)
    {
        var shared = state.Connection.Shared;
        var sync = shared.Sync;
        // Stop the receive loop before the final checkpoint. InvokeAsync drains work
        // already applying through the provider before we inspect the revisions.
        try
        {
            if (sync is not null)
            {
                await shared.DisconnectAsync(CancellationToken.None);
                await sync.InvokeAsync(() => { }, CancellationToken.None);
            }
            var deadline = Environment.TickCount64 + 15000;
            while (true)
            {
                while (state.Busy && Environment.TickCount64 < deadline) await Task.Delay(25);
                if (state.Busy || Environment.TickCount64 >= deadline)
                    throw new IOException(EditorStrings.Get("Saving is still in progress"));
                var linked = folderLink is not null;
                if (!ProjectSavePolicy.NeedsCheckpoint(state.Local, Interlocked.Read(ref state.Changed), state.MetadataSaved,
                    Interlocked.Read(ref state.MetadataChanged), linked, state.Folder, state.MetadataFolder))
                {
                    shared.Crdt.Updated -= OnReplicaUpdated;
                    return;
                }
                var revision = Interlocked.Read(ref state.Changed);
                state.Busy = true;
                try { await SaveCheckpointAsync(state, id, revision); }
                finally { state.Busy = false; UpdateProjectSaveStatus(); }
                // Local changes can arrive while a folder provider is writing.
            }
        }
        catch
        {
            // A failed close leaves the project open and able to sync and retry.
            if (sync is not null) await shared.ConnectAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task SaveProjectFromShortcutAsync()
    {
        try
        {
            await timeline.FlushAppearancesAsync();
            if (saveProgress is not { } state) return;
            while (state.Busy && saveProgress == state && !lifetime.IsCancellationRequested)
                await Task.Delay(25, lifetime.Token);
            if (saveProgress != state) return;
            state.Busy = true;
            try
            {
                var changed = Interlocked.Read(ref state.Changed);
                if (currentId is not { } id) return;
                await SaveCheckpointAsync(state, id, changed);
                if (saveProgress == state) NotifyAction(EditorStrings.Get("Saved locally"));
            }
            finally { state.Busy = false; UpdateProjectSaveStatus(); }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException)
        {
            if (!lifetime.IsCancellationRequested) NotifyAction(exception.Message, error: true);
        }
    }

    private async Task SavePendingChangesAsync()
    {
        if (switching || lifetime.IsCancellationRequested || saveProgress is not { Busy: false } state ||
            currentId is not { } id) return;
        var changed = Interlocked.Read(ref state.Changed);
        var due = ProjectSavePolicy.IsDue(settings.AutosaveMode, settings.AutosaveMinutes, state.LastSave, DateTimeOffset.UtcNow);
        var needsLocalSave = ProjectSavePolicy.NeedsCheckpoint(state.Local, changed, state.MetadataSaved, Interlocked.Read(ref state.MetadataChanged),
            folderLink is not null, state.Folder, state.MetadataFolder);
        if ((!due || !needsLocalSave) && (state.Confirmed >= changed ||
            !state.Connection.CanConfirmServerSave || DateTimeOffset.UtcNow < state.RetryServerAfter ||
            !state.Connection.Shared.IsSynced))
            return;

        state.Busy = true;
        try
        {
            if (due && needsLocalSave)
                await SaveCheckpointAsync(state, id, changed);
            if (state.Connection.CanConfirmServerSave && state.Connection.Shared.IsSynced &&
                state.Confirmed < changed && DateTimeOffset.UtcNow >= state.RetryServerAfter)
            {
                state.RetryServerAfter = DateTimeOffset.UtcNow.AddSeconds(3);
                if (await state.Connection.IsSavedOnServerAsync(id, lifetime.Token))
                    state.Confirmed = changed;
            }
        }
        catch (Exception error) when (error is IOException or HttpRequestException or
            TimeoutException or OperationCanceledException or InvalidOperationException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            // An unconfirmed revision stays dirty and is retried while the project remains open.
        }
        finally
        {
            state.Busy = false;
            if (saveProgress == state) UpdateProjectSaveStatus();
        }
    }
}
