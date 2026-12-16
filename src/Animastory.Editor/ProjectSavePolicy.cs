namespace Animastory;

internal static class ProjectSavePolicy
{
    internal static bool IsDue(string mode, int minutes, DateTimeOffset lastSave, DateTimeOffset now) =>
        mode == "After each action" || mode == "Timed" && now - lastSave >= TimeSpan.FromMinutes(minutes);

    internal static bool NeedsCheckpoint(long local, long changed, long metadataSaved, long metadataChanged, bool linked, long folder, long metadataFolder) =>
        local < changed || metadataSaved < metadataChanged || linked && (folder < changed || metadataFolder < metadataChanged);

    // A checkpoint is committed only after both durable writes finish. A failed folder export
    // therefore remains pending and can be retried by a timer, Ctrl+S or project close.
    internal static async Task CheckpointAsync(Func<Task> flush, Func<Task> export, Action committed)
    {
        await flush();
        await export();
        committed();
    }
}
