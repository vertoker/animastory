using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnimaStory;

public enum MediaKind { Video, Audio }

public sealed record MediaAsset(string FileName, string Name, MediaKind Kind, long DurationMs, bool HasAudio, string? Sha256 = null);

public sealed record TimelineClip(Guid Id, MediaAsset Asset, long StartMs, long InMs, long LengthMs)
{
    [JsonIgnore]
    public long EndMs => StartMs + LengthMs;
    public long SourceTime(long timeMs) => InMs + timeMs - StartMs;
}

public sealed class TimelineDocument
{
    internal const long MaxTimeMs = 7 * 24 * 60 * 60 * 1000L;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<MediaKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private readonly List<TimelineClip> clips = [];
    public IReadOnlyList<TimelineClip> Clips => clips;
    public long DurationMs => clips.Select(clip => clip.EndMs).DefaultIfEmpty().Max();
    public TimelineClip? At(MediaKind lane, long timeMs) => clips.Find(clip =>
        clip.Asset.Kind == lane && timeMs >= clip.StartMs && timeMs < clip.EndMs);

    internal TimelineDocument Copy()
    {
        var copy = new TimelineDocument();
        copy.clips.AddRange(clips);
        return copy;
    }

    internal static TimelineDocument Project(IEnumerable<TimelineClip> clips)
    {
        var result = new TimelineDocument();
        foreach (var lane in clips.GroupBy(clip => clip.Asset.Kind))
        {
            long end = 0;
            foreach (var clip in lane.OrderBy(clip => clip.StartMs).ThenBy(clip => clip.Id))
            {
                var placed = clip with { StartMs = Math.Max(end, clip.StartMs) };
                result.clips.Add(placed);
                end = placed.EndMs;
            }
        }
        return result;
    }

    public TimelineClip Append(MediaAsset asset)
    {
        var start = clips.Where(clip => clip.Asset.Kind == asset.Kind).Select(clip => clip.EndMs).DefaultIfEmpty().Max();
        var clip = new TimelineClip(Guid.NewGuid(), asset, start, 0, asset.DurationMs);
        if (!IsValid(clip)) throw new InvalidDataException("The media duration or file name is invalid.");
        clips.Add(clip);
        return clip;
    }

    public bool Move(Guid id, long timeMs)
    {
        var index = clips.FindIndex(clip => clip.Id == id);
        if (index < 0) return false;
        var moved = clips[index] with { StartMs = timeMs };
        if (!IsValid(moved) || Overlaps(moved)) return false;
        clips[index] = moved;
        return true;
    }

    public TimelineClip? Split(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return null;
        var left = clips[index];
        var right = new TimelineClip(Guid.NewGuid(), left.Asset, timeMs, left.SourceTime(timeMs), left.EndMs - timeMs);
        clips[index] = left with { LengthMs = timeMs - left.StartMs };
        clips.Add(right);
        return right;
    }

    public bool TrimStart(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return false;
        var clip = clips[index];
        clips[index] = clip with { StartMs = timeMs, InMs = clip.SourceTime(timeMs), LengthMs = clip.EndMs - timeMs };
        return true;
    }

    public bool TrimEnd(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return false;
        clips[index] = clips[index] with { LengthMs = timeMs - clips[index].StartMs };
        return true;
    }

    public bool Remove(Guid id) => clips.RemoveAll(clip => clip.Id == id) != 0;

    public static TimelineDocument Load(string file)
    {
        var timeline = new TimelineDocument();
        if (!File.Exists(file)) return timeline;
        using var stream = File.OpenRead(file);
        var snapshot = JsonSerializer.Deserialize<Snapshot>(stream, Json);
        if (snapshot is not { Version: 1, Clips: not null }) throw new InvalidDataException("Unsupported timeline format.");
        foreach (var clip in snapshot.Clips)
        {
            if (clip is null || !IsValid(clip) || timeline.clips.Any(other => other.Id == clip.Id) || timeline.Overlaps(clip))
                throw new InvalidDataException("The timeline contains an invalid clip.");
            timeline.clips.Add(clip);
        }
        return timeline;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
                JsonSerializer.Serialize(stream, new Snapshot(1, clips), Json);
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private int InteriorClip(Guid id, long timeMs) => clips.FindIndex(clip =>
        clip.Id == id && timeMs > clip.StartMs && timeMs < clip.EndMs);

    private bool Overlaps(TimelineClip candidate) => clips.Any(clip => clip.Id != candidate.Id &&
        clip.Asset.Kind == candidate.Asset.Kind && candidate.StartMs < clip.EndMs && clip.StartMs < candidate.EndMs);

    internal static bool IsValid(MediaAsset? asset) => asset is { DurationMs: > 0 and <= MaxTimeMs } &&
        !string.IsNullOrWhiteSpace(asset.Name) && !string.IsNullOrWhiteSpace(asset.FileName) &&
        asset.FileName is not ("." or "..") && asset.FileName.IndexOfAny(['/', '\\', ':', '\0']) < 0 &&
        (asset.Sha256 is null || MediaTransfer.IsHash(asset.Sha256)) && Enum.IsDefined(asset.Kind);

    internal static bool IsValid(TimelineClip clip) => IsValid(clip.Asset) && clip.Id != Guid.Empty && clip.LengthMs > 0 &&
        clip.StartMs >= 0 && clip.StartMs <= 1000 * MaxTimeMs - clip.LengthMs && clip.InMs >= 0 &&
        clip.InMs <= clip.Asset.DurationMs - clip.LengthMs;

    private sealed record Snapshot(int Version, IReadOnlyList<TimelineClip> Clips);
}
