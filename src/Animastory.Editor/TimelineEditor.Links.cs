namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal void FocusLinkedClip() => surface.Focus();

    internal bool JumpToLinkedClip(Guid id, Action? showTimeline = null)
    {
        var clip = workspace?.Snapshot().FindClip(id);
        if (clip is null) return false;
        showTimeline?.Invoke();
        ShowClip(clip);
        return true;
    }
}
