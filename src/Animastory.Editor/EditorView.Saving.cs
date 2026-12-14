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
                await state.Connection.Shared.FlushAsync();
                state.Local = Math.Max(state.Local, changed);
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
        if (state.Local >= changed && (state.Confirmed >= changed ||
            !state.Connection.CanConfirmServerSave || DateTimeOffset.UtcNow < state.RetryServerAfter ||
            !state.Connection.Shared.IsSynced))
            return;

        state.Busy = true;
        try
        {
            if (state.Local < changed)
            {
                await state.Connection.Shared.FlushAsync();
                state.Local = changed;
            }
            if (state.Connection.CanConfirmServerSave && state.Connection.Shared.IsSynced &&
                state.Confirmed < changed && DateTimeOffset.UtcNow >= state.RetryServerAfter)
            {
                state.RetryServerAfter = DateTimeOffset.UtcNow.AddSeconds(3);
                if (await state.Connection.IsSavedOnServerAsync(id, lifetime.Token))
                    state.Confirmed = changed;
            }
        }
        catch (Exception error) when (error is IOException or HttpRequestException or
            TimeoutException or OperationCanceledException or InvalidOperationException or FormatException or ArgumentException)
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
