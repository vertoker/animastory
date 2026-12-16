using System.Text.Json;

namespace Animastory;

// A portable, text-only snapshot; media stays in the project media store.
internal sealed record ProjectBackup(int Version, string Id, string State, string[] Media, string Name);

internal static class ProjectBackups
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    internal static async Task<ProjectBackup> CaptureAsync(ProjectConnection source, string id, string directory)
    {
        ProjectBackup Read() => new(1, id, Convert.ToBase64String(source.Shared.Crdt.EncodeStateAsUpdate()),
            source.Timeline?.Assets().Where(a => a.Sha256 is not null).Select(a => a.Sha256!).Distinct().ToArray() ?? [],
            ProjectMetadataStore.Read(directory, id).Name);
        return source.Shared.Sync is { } sync ? await sync.InvokeAsync(Read, CancellationToken.None) : Read();
    }

    internal static void SavePrevious(string directory, ProjectBackup previous, int limit, DateTimeOffset now)
    {
        var folder = Path.Combine(directory, "backups");
        Directory.CreateDirectory(folder);
        var existing = Directory.GetFiles(folder, "backup-*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToArray();
        if (existing.Length > 0 && now - File.GetLastWriteTimeUtc(existing[0]) < TimeSpan.FromMinutes(5))
        {
            if (limit > 0) foreach (var old in existing.Skip(limit)) File.Delete(old);
            return;
        }
        var path = Path.Combine(folder, $"backup-{now:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.json");
        var temp = path + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(previous, Json)); File.Move(temp, path); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        if (limit > 0)
            foreach (var old in Directory.GetFiles(folder, "backup-*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(limit)) File.Delete(old);
    }
}
