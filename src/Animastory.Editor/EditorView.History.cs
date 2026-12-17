using Bit.Bcrdt;

namespace Animastory;

public sealed partial class EditorView
{
    private BcrdtUndoManager? editHistory;
    public bool CanUndoEdit => scriptDraftActive ? script.CanUndo : timeline.HasPendingAppearance || editHistory?.CanUndo == true;
    public bool CanRedoEdit => scriptDraftActive ? script.CanRedo : !timeline.HasPendingAppearance && editHistory?.CanRedo == true;

    // The presence roster and the activity log are intentionally outside the undo scope.
    internal static BcrdtUndoManager CreateHistory(BcrdtCollaborativeDocument shared)
    {
        var doc = shared.Crdt;
        return shared.CreateUndoManager(new BcrdtUndoManagerOptions
        {
            CaptureTimeout = TimeSpan.Zero, MaxStackItems = 500
        }, shared.Text("script"), doc.GetMap("clips"), doc.GetMap("timeline-v1"),
            doc.GetMap("timeline-tracks-v1"), doc.GetMap("timeline-removed-v1"), doc.GetMap("media-v1"));
    }

    private bool HistoryShortcut(string gesture)
    {
        if (!workspaceRoot.IsVisible || settingsScreen?.IsVisible == true || !HasOpenProject || switching) return false;
        if (settings.ShortcutMatches(AppCommand.Undo, gesture)) DesktopUndo();
        else if (settings.ShortcutMatches(AppCommand.Redo, gesture)) DesktopRedo();
        else return false;
        return true;
    }

    private async Task ReplayAsync(bool redo)
    {
        if (switching || connection is not { } current || editHistory is not { } history) return;
        try
        {
            // An unfinished drag has no history entry yet. Cancelling it consumes
            // the command, leaving the previous committed edit and redo stack intact.
            if (timeline.CancelEditingGesture()) return;
            // An incomplete Markdown marker exists only in the local editor buffer.
            if (scriptDraftActive)
            {
                if (redo) script.Redo(); else script.Undo();
                return;
            }
            await timeline.FlushAppearancesAsync();
            if (current != connection || switching) return;
            var playhead = timeline.HistoryPlayhead();
            bool Replay()
            {
                if (current != connection || (redo ? history.Redo() : history.Undo()) is null) return false;
                current.Session.Record(redo ? "Redo" : "Undo");
                return true;
            }
            var changed = current.Shared.Sync is { } sync ? await sync.InvokeAsync(Replay, lifetime.Token) : Replay();
            if (changed && current == connection)
            {
                if (playhead is { } old) timeline.RestoreHistoryPlayhead(old.Clip, old.Time);
                RefreshDocument();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested || current != connection) { }
        catch (Exception error) { NotifyAction(error.Message, error: true); }
        finally { toolbar.UpdateHistory(CanUndoEdit, CanRedoEdit); }
    }
}
