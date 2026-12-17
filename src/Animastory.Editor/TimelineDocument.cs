using System.Text.Json;
using System.Text.Json.Serialization;

namespace Animastory;

public enum MediaKind { Video, Audio }

public sealed record MediaAsset(string FileName, string Name, MediaKind Kind, long DurationMs, bool HasAudio, string? Sha256 = null,
    string? AuthorName = null, string? AuthorDevice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsStill = false);

public sealed record TimelineTrack(Guid Id, MediaKind Kind, int Order,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false);

public readonly record struct ClipAppearance(double Scale, double X, double Y, double Opacity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Rotation = 0,
    [property: JsonPropertyName("scaleY"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? VerticalScale = null)
{
    public static ClipAppearance Default => new(1, 0, 0, 1);
    // Older projects only store "scale". Keep that representation for uniform scaling.
    [JsonIgnore] public double ScaleX => Scale;
    [JsonIgnore] public double ScaleY => VerticalScale ?? Scale;
    internal ClipAppearance WithScale(double x, double y) => this with { Scale = x, VerticalScale = x == y ? null : y };
    internal bool IsValid => ScaleX is >= .1 and <= 4 && ScaleY is >= .1 and <= 4 && X is >= -1 and <= 1 && Y is >= -1 and <= 1 &&
        Opacity is >= 0 and <= 1 && Rotation is >= -180 and <= 180;
}

public sealed record TimelineClip(Guid Id, MediaAsset Asset, long StartMs, long InMs, long LengthMs, Guid TrackId = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClipAppearance? Appearance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AudioMuted = false)
{
    [JsonIgnore]
    public long EndMs => StartMs + LengthMs;
    [JsonIgnore]
    public ClipAppearance Visual => Appearance ?? ClipAppearance.Default;
    [JsonIgnore]
    public bool Audible => Asset.HasAudio && !AudioMuted;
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
    private ClipIndex? index;
    public IReadOnlyList<TimelineClip> Clips => clips;
    public IReadOnlyList<TimelineTrack> Tracks => tracks;
    public long DurationMs => Index.Duration;
    public TimelineClip? At(MediaKind kind, long timeMs)
    {
        for (var index = tracks.Count - 1; index >= 0; index--)
            if (tracks[index].Kind == kind && !tracks[index].Disabled && At(tracks[index].Id, timeMs) is { } clip) return clip;
        return null;
    }

    public TimelineClip? At(Guid track, long timeMs)
    {
        if (!Index.ByTrack.TryGetValue(track, out var lane)) return null;
        var position = UpperBound(lane, timeMs) - 1;
        return position >= 0 && timeMs < lane[position].EndMs ? lane[position] : null;
    }

    public TimelineClip? FindClip(Guid id) => Index.ById.GetValueOrDefault(id);
    public bool HasClips(Guid track) => Index.ByTrack.ContainsKey(track);

    // Sorted, allocation-free view for rendering a single non-overlapping lane.
    public ReadOnlySpan<TimelineClip> TrackRange(Guid track, long startMs, long endMs)
    {
        if (endMs <= startMs || !Index.ByTrack.TryGetValue(track, out var lane)) return ReadOnlySpan<TimelineClip>.Empty;
        var low = 0;
        var high = lane.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (lane[middle].EndMs <= startMs) low = middle + 1; else high = middle;
        }
        var first = low;
        high = lane.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (lane[middle].StartMs < endMs) low = middle + 1; else high = middle;
        }
        return lane.AsSpan(first, low - first);
    }

    private static int UpperBound(TimelineClip[] lane, long time)
    {
        var low = 0;
        var high = lane.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (lane[middle].StartMs <= time) low = middle + 1; else high = middle;
        }
        return low;
    }

    public Guid TrackFor(TimelineClip clip) => clip.TrackId == Guid.Empty ? DefaultTrack(clip.Asset.Kind).Id : clip.TrackId;

    public long? ClipBoundary(long positionMs, bool forward, Guid? track = null)
    {
        var starts = track is Guid id ? Index.ByTrack.GetValueOrDefault(id) : Index.ByStart;
        if (starts is null) return null;
        var at = UpperBound(starts, positionMs);
        if (forward) return at < starts.Length ? starts[at].StartMs : null;
        while (at > 0 && starts[at - 1].StartMs >= positionMs) at--;
        return at > 0 ? starts[at - 1].StartMs : null;
    }

    internal TimelineDocument Copy()
    {
        var copy = new TimelineDocument();
        copy.clips.AddRange(clips);
        copy.tracks.Clear();
        copy.tracks.AddRange(tracks);
        return copy;
    }

    internal static TimelineDocument Project(IEnumerable<TimelineClip> clips, IEnumerable<TimelineTrack>? tracks = null,
        Func<Guid, bool>? removed = null)
    {
        var result = new TimelineDocument();
        if (tracks is not null)
        {
            foreach (var track in tracks.Where(IsValidTrack).OrderBy(track => track.Order).ThenBy(track => track.Id))
            {
                if (track.Order == 0) result.SetDisabled(track.Id, track.Disabled);
                else result.tracks.Add(track);
            }
        }
        if (removed is not null) result.tracks.RemoveAll(t => removed(t.Id));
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

    public bool SetDisabled(Guid id, bool disabled)
    {
        var row = tracks.FindIndex(track => track.Id == id);
        if (row < 0 || tracks[row].Disabled == disabled) return false;
        tracks[row] = tracks[row] with { Disabled = disabled };
        return true;
    }

    public TimelineTrack AddTrack(MediaKind kind)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        var order = tracks.Where(track => track.Kind == kind).Select(track => track.Order).DefaultIfEmpty().Max();
        var added = new TimelineTrack(Guid.NewGuid(), kind, checked(order + 1));
        tracks.Add(added);
        return added;
    }

    public TimelineClip Append(MediaAsset asset, Guid? track = null)
    {
        if (!IsValid(asset)) throw new InvalidDataException("Invalid media.");
        var id = track ?? (tracks.FirstOrDefault(t => t.Kind == asset.Kind) ?? AddTrack(asset.Kind)).Id;
        var start = clips.Where(clip => TrackFor(clip) == id).Select(clip => clip.EndMs).DefaultIfEmpty().Max();
        return Insert(asset, id, start);
    }

    public TimelineClip Insert(MediaAsset asset, Guid track, long start)
    {
        var clip = new TimelineClip(Guid.NewGuid(), asset, start, 0, asset.DurationMs, track);
        if (!IsValid(clip) || !Accepts(clip)) throw new InvalidDataException("Choose a compatible track and valid clip range.");
        if (Overlaps(clip)) throw new InvalidOperationException("The clip overlaps another clip on this track.");
        clips.Add(clip);
        index = null;
        return clip;
    }

    public bool RemoveTrack(Guid id)
    {
        if (tracks.RemoveAll(t => t.Id == id) == 0) return false;
        clips.RemoveAll(c => TrackFor(c) == id);
        index = null;
        return true;
    }

    // Overwrite a half-open interval. Only the new right-hand fragment needs a new identity.
    internal TimelineClip Overwrite(MediaAsset asset, Guid track, long start) =>
        Overwrite(new TimelineClip(Guid.NewGuid(), asset, start, 0, asset.DurationMs, track));

    internal TimelineClip Overwrite(TimelineClip incoming)
    {
        if (!IsValid(incoming) || !Accepts(incoming) || incoming.EndMs > MaxTimeMs)
            throw new InvalidDataException("Choose a compatible track and valid clip range.");
        var lane = TrackFor(incoming);
        var survivors = new List<TimelineClip>();
        foreach (var old in TrackRange(lane, incoming.StartMs, incoming.EndMs))
        {
            if (old.Id == incoming.Id) continue;
            var left = old.StartMs < incoming.StartMs;
            if (left) survivors.Add(old with { LengthMs = incoming.StartMs - old.StartMs });
            if (old.EndMs > incoming.EndMs)
                survivors.Add(old with
                {
                    Id = left ? Guid.NewGuid() : old.Id, StartMs = incoming.EndMs,
                    InMs = old.SourceTime(incoming.EndMs), LengthMs = old.EndMs - incoming.EndMs
                });
        }
        clips.RemoveAll(c => c.Id == incoming.Id || TrackFor(c) == lane && c.StartMs < incoming.EndMs && incoming.StartMs < c.EndMs);
        clips.AddRange(survivors);
        clips.Add(incoming);
        index = null;
        return incoming;
    }

    internal TimelineClip ResizeEdge(TimelineClip clip, bool left, long time)
    {
        var lane = Index.ByTrack[TrackFor(clip)];
        var at = UpperBound(lane, clip.StartMs) - 1;
        if (left)
        {
            var min = Math.Max(at > 0 ? lane[at - 1].EndMs : 0, clip.Asset.IsStill ? 0 : clip.StartMs - clip.InMs);
            var start = Math.Clamp(time, min, clip.EndMs - 1);
            return clip with { StartMs = start, InMs = clip.Asset.IsStill ? 0 : clip.SourceTime(start), LengthMs = clip.EndMs - start };
        }
        var max = Math.Min(at + 1 < lane.Length ? lane[at + 1].StartMs : MaxTimeMs,
            clip.Asset.IsStill ? MaxTimeMs : clip.StartMs + clip.Asset.DurationMs - clip.InMs);
        var end = Math.Clamp(time, clip.StartMs + 1, max);
        return clip with { LengthMs = end - clip.StartMs, InMs = clip.Asset.IsStill ? 0 : clip.InMs };
    }

    internal bool ApplyResize(TimelineClip original, bool left, long time)
    {
        var at = clips.IndexOf(original);
        if (at < 0) return false;
        var resized = ResizeEdge(original, left, time);
        if (resized == original || !IsValid(resized)) return false;
        clips[at] = resized;
        index = null;
        return true;
    }

    internal TimelineClip? InsertCopy(TimelineClip source, Guid track, long start)
    {
        if (start < 0 || !tracks.Any(row => row.Id == track && row.Kind == source.Asset.Kind)) return null;
        // Find the first interval that fits, without modifying existing clips.
        foreach (var other in clips.Where(clip => TrackFor(clip) == track).OrderBy(clip => clip.StartMs))
        {
            if (other.EndMs <= start) continue;
            if (source.LengthMs <= other.StartMs - start) break;
            start = other.EndMs;
        }
        if (start > MaxTimeMs - source.LengthMs) return null;
        var copy = source with { Id = Guid.NewGuid(), TrackId = track, StartMs = start };
        if (!IsValid(copy) || !Accepts(copy)) return null;
        clips.Add(copy);
        index = null;
        return copy;
    }

    public bool Move(Guid id, long timeMs, Guid? track = null)
    {
        var index = clips.FindIndex(clip => clip.Id == id);
        if (index < 0) return false;
        var moved = clips[index] with { StartMs = timeMs, TrackId = track ?? clips[index].TrackId };
        if (!IsValid(moved) || !Accepts(moved) || Overlaps(moved)) return false;
        clips[index] = moved;
        this.index = null;
        return true;
    }

    internal bool CanPlace(Guid id, long timeMs, Guid track) =>
        FindClip(id) is { } original && timeMs >= 0 && timeMs <= MaxTimeMs - original.LengthMs &&
        tracks.Exists(t => t.Id == track && t.Kind == original.Asset.Kind);

    internal bool CanMove(Guid id, long timeMs, Guid track)
    {
        var clip = FindClip(id);
        if (clip is null) return false;
        var moved = clip with { StartMs = timeMs, TrackId = track };
        if (!IsValid(moved) || !Accepts(moved)) return false;
        foreach (var other in TrackRange(track, moved.StartMs, moved.EndMs))
            if (other.Id != id) return false;
        return true;
    }

    public bool SetStillDuration(Guid id, long durationMs)
    {
        var index = clips.FindIndex(clip => clip.Id == id && clip.Asset.IsStill);
        if (index < 0 || durationMs <= 0 || durationMs > MaxTimeMs) return false;
        var changed = clips[index] with { LengthMs = durationMs };
        if (!IsValid(changed) || Overlaps(changed)) return false;
        clips[index] = changed;
        this.index = null;
        return true;
    }

    public bool SetAppearance(Guid id, ClipAppearance appearance)
    {
        var index = clips.FindIndex(clip => clip.Id == id && clip.Asset.Kind == MediaKind.Video);
        if (index < 0 || !appearance.IsValid) return false;
        clips[index] = clips[index] with { Appearance = appearance == ClipAppearance.Default ? null : appearance };
        this.index = null;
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
        this.index = null;
        return right;
    }

    public bool TrimStart(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return false;
        var clip = clips[index];
        clips[index] = clip with { StartMs = timeMs, InMs = clip.SourceTime(timeMs), LengthMs = clip.EndMs - timeMs };
        this.index = null;
        return true;
    }

    public bool TrimEnd(Guid id, long timeMs)
    {
        var index = InteriorClip(id, timeMs);
        if (index < 0) return false;
        clips[index] = clips[index] with { LengthMs = timeMs - clips[index].StartMs };
        this.index = null;
        return true;
    }

    public bool Remove(Guid id)
    {
        var removed = clips.RemoveAll(clip => clip.Id == id) != 0;
        if (removed) index = null;
        return removed;
    }

    internal static bool CanReplaceSource(TimelineClip clip, MediaAsset asset) =>
        asset.Kind == clip.Asset.Kind && asset.FileName != clip.Asset.FileName &&
        (asset.IsStill || asset.DurationMs >= clip.LengthMs);

    internal TimelineClip? ReplaceSource(TimelineClip original, MediaAsset asset)
    {
        var at = clips.FindIndex(clip => clip.Id == original.Id && clip.Asset == original.Asset);
        if (at < 0 || !CanReplaceSource(clips[at], asset)) return null;
        var replacement = clips[at] with { Asset = asset, InMs = 0 };
        if (!IsValid(replacement)) return null;
        clips[at] = replacement;
        index = null;
        return replacement;
    }

    internal bool SetAudioMuted(Guid id, bool muted)
    {
        var at = clips.FindIndex(clip => clip.Id == id && clip.Asset.HasAudio && clip.AudioMuted != muted);
        if (at < 0) return false;
        clips[at] = clips[at] with { AudioMuted = muted };
        index = null;
        return true;
    }

    private ClipIndex Index => index ??= BuildIndex();
    private ClipIndex BuildIndex()
    {
        var byTrack = clips.GroupBy(TrackFor).ToDictionary(group => group.Key,
            group => group.OrderBy(clip => clip.StartMs).ToArray());
        return new ClipIndex(clips.Select(clip => clip.EndMs).DefaultIfEmpty().Max(),
            clips.ToDictionary(clip => clip.Id), byTrack, clips.OrderBy(clip => clip.StartMs).ToArray());
    }
    private sealed record ClipIndex(long Duration, Dictionary<Guid, TimelineClip> ById,
        Dictionary<Guid, TimelineClip[]> ByTrack, TimelineClip[] ByStart);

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
            if (snapshot.RemovedMainTracks is { } deleted)
                timeline.tracks.RemoveAll(t => t.Order == 0 && deleted.Contains(t.Id));
            if (snapshot.DisabledMainTracks is not null)
                foreach (var id in snapshot.DisabledMainTracks)
                    if (id == MainAudio.Id || id == MainVideo.Id) timeline.SetDisabled(id, true);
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
        JsonSerializer.Serialize(stream, new Snapshot(2, clips, tracks.Where(IsAdditionalTrack).ToArray(),
            tracks.Where(track => track.Order == 0 && track.Disabled).Select(track => track.Id).ToArray(),
            new[] { MainVideo.Id, MainAudio.Id }.Where(id => !tracks.Any(t => t.Id == id)).ToArray()), Json);

    private int InteriorClip(Guid id, long timeMs) => clips.FindIndex(clip =>
        clip.Id == id && timeMs > clip.StartMs && timeMs < clip.EndMs);

    private bool Overlaps(TimelineClip candidate) => clips.Any(clip => clip.Id != candidate.Id &&
        TrackFor(clip) == TrackFor(candidate) && candidate.StartMs < clip.EndMs && clip.StartMs < candidate.EndMs);

    private bool Accepts(TimelineClip clip) => tracks.Exists(track => track.Id == TrackFor(clip) && track.Kind == clip.Asset.Kind);
    private static TimelineTrack DefaultTrack(MediaKind kind) => kind == MediaKind.Video ? MainVideo : MainAudio;
    internal static bool IsAdditionalTrack(TimelineTrack track) =>
        track.Id != Guid.Empty && track.Id != MainVideo.Id && track.Id != MainAudio.Id && track.Order > 0 && Enum.IsDefined(track.Kind);
    internal static bool IsValidTrack(TimelineTrack track) => IsAdditionalTrack(track) ||
        (track.Order == 0 && Enum.IsDefined(track.Kind) && track.Id == DefaultTrack(track.Kind).Id);

    internal static bool IsValid(MediaAsset? asset) => asset is { DurationMs: > 0 and <= MaxTimeMs } &&
        !string.IsNullOrWhiteSpace(asset.Name) && !string.IsNullOrWhiteSpace(asset.FileName) &&
        asset.FileName is not ("." or "..") && asset.FileName.IndexOfAny(['/', '\\', ':', '\0']) < 0 &&
        (asset.Sha256 is null || MediaTransfer.IsHash(asset.Sha256)) && Enum.IsDefined(asset.Kind) &&
        (!asset.IsStill || (asset.Kind == MediaKind.Video && !asset.HasAudio));

    internal static bool IsValid(TimelineClip clip) => IsValid(clip.Asset) && clip.Id != Guid.Empty && clip.LengthMs > 0 &&
        clip.StartMs >= 0 && clip.StartMs <= 1000 * MaxTimeMs - clip.LengthMs && clip.InMs >= 0 &&
        (clip.Asset.IsStill ? clip.InMs <= MaxTimeMs - clip.LengthMs : clip.InMs <= clip.Asset.DurationMs - clip.LengthMs) &&
        (clip.Appearance is null || (clip.Asset.Kind == MediaKind.Video && clip.Visual.IsValid));

    private sealed record Snapshot(int Version, IReadOnlyList<TimelineClip> Clips, IReadOnlyList<TimelineTrack>? Tracks,
        IReadOnlyList<Guid>? DisabledMainTracks = null, IReadOnlyList<Guid>? RemovedMainTracks = null);
}
