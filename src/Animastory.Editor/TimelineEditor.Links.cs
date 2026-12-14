namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal bool JumpToLinkedClip(Guid id)
    {
        var clip = workspace?.Snapshot().FindClip(id);
        if (clip is null) return false;
        ShowClip(clip);
        return true;
    }
}
