using System.Text.Json;
using System.Text.Json.Serialization;

namespace Animastory;

public enum MediaKind { Video, Audio }

public sealed record MediaAsset(string FileName, string Name, MediaKind Kind, long DurationMs, bool HasAudio, string? Sha256 = null,
    string? AuthorName = null, string? AuthorDevice = null);

public sealed record TimelineTrack(Guid Id, MediaKind Kind, int Order);

public readonly record struct ClipAppearance(double Scale, double X, double Y, double Opacity)
{
    public static ClipAppearance Default => new(1, 0, 0, 1);
    internal bool IsValid => Scale is >= .1 and <= 4 && X is >= -1 and <= 1 && Y is >= -1 and <= 1 && Opacity is >= 0 and <= 1;
}

public sealed record TimelineClip(Guid Id, MediaAsset Asset, long StartMs, long InMs, long LengthMs, Guid TrackId = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClipAppearance? Appearance = null)
{
    [JsonIgnore]
    public long EndMs => StartMs + LengthMs;
    [JsonIgnore]
    public ClipAppearance Visual => Appearance ?? ClipAppearance.Default;
    public long SourceTime(long timeMs) => InMs + timeMs - StartMs;

    internal bool SharesTiming(TimelineClip other) => Id == other.Id && Asset == other.Asset && TrackId == other.TrackId &&
        StartMs == other.StartMs && InMs == other.InMs && LengthMs == other.LengthMs;
}

public sealed class TimelineDocument
{
    internal const long MaxTimeMs = 7 * 24 * 60 * 60 * 1000L;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<MediaKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    internal static readonly TimelineTrack MainVideo = new(new Guid("00000000-0000-0000-0000-000000000001"), MediaKind.Video, 0);
    internal static readonly TimelineTrack MainAudio = new(new Guid("00000000-0000-0000-0000-000000000002"), MediaKind.Audio, 0);
    private readonly List<TimelineClip> clips = [];
    private readonly List<TimelineTrack> tracks = [MainVideo, MainAudio];
    public IReadOnlyList<TimelineClip> Clips => clips;
    public IReadOnlyList<TimelineTrack> Tracks => tracks;
    public long DurationMs => clips.Select(clip => clip.EndMs).DefaultIfEmpty().Max();
    public TimelineClip? At(MediaKind kind, long timeMs)
    {
        for (var index = tracks.Count - 1; index >= 0; index--)
            if (tracks[index].Kind == kind && At(tracks[index].Id, timeMs) is { } clip) return clip;
        return null;
    }

    public TimelineClip? At(Guid track, long timeMs) => clips.Find(clip =>
        TrackFor(clip) == track && timeMs >= clip.StartMs && timeMs < clip.EndMs);

    public Guid TrackFor(TimelineClip clip) => clip.TrackId == Guid.Empty ? DefaultTrack(clip.Asset.Kind).Id : clip.TrackId;

    public long? ClipBoundary(long positionMs, bool forward, Guid? track = null)
    {
        long? result = null;
        foreach (var clip in clips)
        {
            if (track is not null && TrackFor(clip) != track) continue;
            var start = clip.StartMs;
            if (forward ? start > positionMs && (result is null || start < result)
                        : start < positionMs && (result is null || start > result)) result = start;
        }
        return result;
    }

    internal TimelineDocument Copy()
    {
        var copy = new TimelineDocument();
        copy.clips.AddRange(clips);
        copy.tracks.AddRange(tracks.Skip(2));
        return copy;
    }

    internal static TimelineDocument Project(IEnumerable<TimelineClip> clips, IEnumerable<TimelineTrack>? tracks = null)
    {
        var result = new TimelineDocument();
        if (tracks is not null) result.tracks.AddRange(tracks.Where(IsAdditionalTrack).OrderBy(track => track.Order).ThenBy(track => track.Id));
        var known = result.tracks.ToDictionary(track => track.Id);
        foreach (var lane in clips.GroupBy(result.TrackFor))
        {
            if (!known.TryGetValue(lane.Key, out var track)) continue;
            long end = 0;
            foreach (var clip in lane.OrderBy(clip => clip.StartMs).ThenBy(clip => clip.Id))
            {
                if (clip.Asset.Kind != track.Kind) continue;
                var placed = clip with { StartMs = Math.Max(end, clip.StartMs) };
                if (!IsValid(placed)) continue;
                result.clips.Add(placed);
                end = placed.EndMs;
            }
        }
        return result;
    }

    public TimelineTrack AddTrack(MediaKind kind)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        var order = tracks.Where(track => track.Kind == kind).Max(track => track.Order);
        var added = new TimelineTrack(Guid.NewGuid(), kind, checked(order + 1));
        tracks.Add(added);
        return added;
    }

    public TimelineClip Append(MediaAsset asset, Guid? track = null)
    {
        var id = track ?? DefaultTrack(asset.Kind).Id;
        var start = clips.Where(clip => TrackFor(clip) == id).Select(clip => clip.EndMs).DefaultIfEmpty().Max();
        return Insert(asset, id, start);
    }

    public TimelineClip Insert(MediaAsset asset, Guid track, long start)
    {
        var clip = new TimelineClip(Guid.NewGuid(), asset, start, 0, asset.DurationMs, track);
        if (!IsValid(clip) || !Accepts(clip)) throw new InvalidDataException("Choose a compatible track and valid clip range.");
        if (Overlaps(clip)) throw new InvalidOperationException("The clip overlaps another clip on this track.");
        clips.Add(clip);
        return clip;
    }

    public bool Move(Guid id, long timeMs, Guid? track = null)
    {
        var index = clips.FindIndex(clip => clip.Id == id);
        if (index < 0) return false;
        var moved = clips[index] with { StartMs = timeMs, TrackId = track ?? clips[index].TrackId };
        if (!IsValid(moved) || !Accepts(moved) || Overlaps(moved)) return false;
        clips[index] = moved;
        return true;
    }

    public bool SetAppearance(Guid id, ClipAppearance appearance)
    {
        var index = clips.FindIndex(clip => clip.Id == id && clip.Asset.Kind == MediaKind.Video);
        if (index < 0 || !appearance.IsValid) return false;
        clips[index] = clips[index] with { Appearance = appearance == ClipAppearance.Default ? null : appearance };
        return true;
    }

    public TimelineClip? Split(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return null;
        var left = clips[index];
        var right = left with { Id = Guid.NewGuid(), StartMs = timeMs, InMs = left.SourceTime(timeMs), LengthMs = left.EndMs - timeMs };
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
        if (snapshot is not { Version: 1 or 2, Clips: not null }) throw new InvalidDataException("Unsupported timeline format.");
        if (snapshot.Version == 2)
        {
            if (snapshot.Tracks is null || snapshot.Tracks.Any(track => track is null || !IsAdditionalTrack(track)) ||
                snapshot.Tracks.Select(track => track.Id).Distinct().Count() != snapshot.Tracks.Count)
                throw new InvalidDataException("The timeline contains an invalid track.");
            timeline.tracks.AddRange(snapshot.Tracks.OrderBy(track => track.Order).ThenBy(track => track.Id));
        }
        foreach (var clip in snapshot.Clips)
        {
            if (clip is null || !IsValid(clip) || !timeline.Accepts(clip) || timeline.clips.Any(other => other.Id == clip.Id) || timeline.Overlaps(clip))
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
            using (var stream = File.Create(temporary)) Write(stream);
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal void Write(Stream stream) =>
        JsonSerializer.Serialize(stream, new Snapshot(2, clips, tracks.Skip(2).ToArray()), Json);

    private int InteriorClip(Guid id, long timeMs) => clips.FindIndex(clip =>
        clip.Id == id && timeMs > clip.StartMs && timeMs < clip.EndMs);

    private bool Overlaps(TimelineClip candidate) => clips.Any(clip => clip.Id != candidate.Id &&
        TrackFor(clip) == TrackFor(candidate) && candidate.StartMs < clip.EndMs && clip.StartMs < candidate.EndMs);

    private bool Accepts(TimelineClip clip) => tracks.Exists(track => track.Id == TrackFor(clip) && track.Kind == clip.Asset.Kind);
    private static TimelineTrack DefaultTrack(MediaKind kind) => kind == MediaKind.Video ? MainVideo : MainAudio;
    internal static bool IsAdditionalTrack(TimelineTrack track) =>
        track.Id != Guid.Empty && track.Id != MainVideo.Id && track.Id != MainAudio.Id && track.Order > 0 && Enum.IsDefined(track.Kind);

    internal static bool IsValid(MediaAsset? asset) => asset is { DurationMs: > 0 and <= MaxTimeMs } &&
        !string.IsNullOrWhiteSpace(asset.Name) && !string.IsNullOrWhiteSpace(asset.FileName) &&
        asset.FileName is not ("." or "..") && asset.FileName.IndexOfAny(['/', '\\', ':', '\0']) < 0 &&
        (asset.Sha256 is null || MediaTransfer.IsHash(asset.Sha256)) && Enum.IsDefined(asset.Kind);

    internal static bool IsValid(TimelineClip clip) => IsValid(clip.Asset) && clip.Id != Guid.Empty && clip.LengthMs > 0 &&
        clip.StartMs >= 0 && clip.StartMs <= 1000 * MaxTimeMs - clip.LengthMs && clip.InMs >= 0 &&
        clip.InMs <= clip.Asset.DurationMs - clip.LengthMs &&
        (clip.Appearance is null || (clip.Asset.Kind == MediaKind.Video && clip.Visual.IsValid));

    private sealed record Snapshot(int Version, IReadOnlyList<TimelineClip> Clips, IReadOnlyList<TimelineTrack>? Tracks);
}
