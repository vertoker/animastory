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

    private void UpdateProjectSaveStatus()
    {
        var state = saveProgress;
        var changed = state is null ? 0 : Interlocked.Read(ref state.Changed);
        var savedToDevice = state is null || state.Local >= changed && (folderLink is null || state.Folder >= changed);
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
        var next = await ProjectBackups.CaptureAsync(state.Connection, id, directory);
        if (settings.BackupsEnabled && state.Previous is { } previous && state.Local < changed)
        {
            try { ProjectBackups.SavePrevious(directory, previous, settings.BackupLimit, DateTimeOffset.UtcNow); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { NotifyAction(EditorStrings.Format("Could not create project backup: {0}", error.Message), error: true); }
        }
        await state.Connection.Shared.FlushAsync();
        if (folderLink is not null) await FlushFolderAsync(state.Connection, id, folderLink, force: false);
        state.Previous = next;
        state.Local = Math.Max(state.Local, changed);
        state.LastSave = DateTimeOffset.UtcNow;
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
        var due = settings.AutosaveMode == "After each action" || settings.AutosaveMode == "Timed" &&
            DateTimeOffset.UtcNow - state.LastSave >= TimeSpan.FromMinutes(settings.AutosaveMinutes);
        var needsLocalSave = state.Local < changed || folderLink is not null && state.Folder < changed;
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
