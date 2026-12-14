namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal Func<AppCommand, string>? ShortcutLabel { get; set; }
    private TimelineClip? copiedClip;
    private WorkspaceTimeline? copiedFrom;

    internal bool CopySelectedClip()
    {
        if (selected is not Guid id || document.FindClip(id) is not { } clip || workspace is null) return false;
        copiedClip = clip with { Appearance = AppearanceFor(clip) };
        copiedFrom = workspace;
        return true;
    }

    private bool CanPasteClip() => !clipChangeInFlight && copiedClip is { } clip && copiedFrom == workspace &&
        selectedTrack?.Kind == clip.Asset.Kind;

    internal bool PasteSelectedClip()
    {
        if (!CanPasteClip()) return false;
        _ = PasteClipAsync(false);
        return true;
    }

    private async Task PasteClipAsync(bool duplicate)
    {
        if (clipChangeInFlight || workspace is not { } current) return;
        var source = duplicate && selected is Guid id ? document.FindClip(id) : copiedClip;
        if (source is null || (!duplicate && copiedFrom != current)) return;
        var track = duplicate ? document.TrackFor(source) : selectedTrack?.Id;
        if (track is not Guid target || !document.Tracks.Any(row => row.Id == target && row.Kind == source.Asset.Kind)) return;
        var start = duplicate ? source.EndMs : position;
        if (duplicate) source = source with { Appearance = AppearanceFor(source) };
        clipChangeInFlight = true;
        var cancel = workspaceLifetime.Token;
        try
        {
            Activated?.Invoke();
            Pause();
            await FlushAppearancesAsync();
            if (cancel.IsCancellationRequested || workspace != current) return;
            var inserted = await current.EditAsync(next => duplicate ? next.InsertCopy(source, target, start)
                : next.Overwrite(source with { Id = Guid.NewGuid(), StartMs = start, TrackId = target }), cancel,
                duplicate ? "Duplicated clip" : "Pasted clip", source.Asset.Name);
            if (cancel.IsCancellationRequested || workspace != current) return;
            if (inserted is null) { SetMessage("Choose an open range on the same lane."); return; }
            ShowClip(inserted);
            SetMessage(null);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) { SetMessage(error.Message); }
        finally { clipChangeInFlight = false; RefreshControls(); }
    }

    private void SelectAdjacentTrack(int direction)
    {
        var rows = surface.Rows;
        if (rows.Count == 0) return;
        var index = Array.FindIndex(rows.ToArray(), row => row.Id == selectedTrack?.Id);
        var next = Math.Clamp(index < 0 ? 0 : index + direction, 0, rows.Count - 1);
        var track = rows[next];
        SelectTrack(track, document.At(track.Id, position)?.Id);
    }
}
