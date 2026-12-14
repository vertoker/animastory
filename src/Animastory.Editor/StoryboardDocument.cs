using Bit.Bcrdt;

namespace Animastory;

public sealed class StoryboardDocument(BcrdtDocument document, ProjectSession? session = null)
{
    private BcrdtText Text => document.GetText("script");
    private BcrdtMap Links => document.GetMap("clips");

    public string Script => document.Transact(_ => Text.ToString());

    public void Edit(int offset, int removed, string inserted)
    {
        using var change = document.BeginTransaction();
        if (removed > 0) Text.Delete(offset, removed);
        if (inserted.Length > 0) Text.Insert(offset, inserted);
        if (removed > 0 || inserted.Length > 0) session?.Record("Edited script");
    }

    public string Attach(int start, int length, string name) => AttachCore(start, length, name, null);

    public string AttachClip(int start, int length, Guid clipId, string name)
    {
        if (clipId == Guid.Empty) throw new ArgumentException("A timeline clip ID is required.", nameof(clipId));
        return AttachCore(start, length, name, clipId);
    }

    private string AttachCore(int start, int length, string name, Guid? clipId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var change = document.BeginTransaction();
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, Text.Count - length);

        var id = Guid.NewGuid().ToString("N");
        var clip = new BcrdtMap();
        clip.Set("name", name.Trim());
        if (clipId is Guid timelineId) clip.Set("timelineClipId", timelineId.ToString("D"));
        clip.Set("quote", Text.ToString().Substring(start, length));
        clip.Set("start", BcrdtRelativePosition.FromIndex(Text, start, association: 1).Encode());
        clip.Set("end", BcrdtRelativePosition.FromIndex(Text, start + length, association: -1).Encode());
        Links.Set(id, clip);
        session?.Record("Linked clip to script", name.Trim());
        return id;
    }

    internal void UpdateMarkdownLinks(IReadOnlyList<ScriptLinksMarkdown.Range> ranges, IReadOnlySet<string>? previousIds = null)
    {
        var existing = Clips().ToDictionary(link => link.Id);
        using var change = document.BeginTransaction();
        var ids = ranges.Select(range => range.Id).ToHashSet();
        foreach (var id in existing.Keys.Where(id => !ids.Contains(id) && (previousIds?.Contains(id) ?? true))) Links.Delete(id);
        foreach (var range in ranges)
        {
            if (existing.TryGetValue(range.Id, out var old) && old.Start == range.Start && old.Length == range.Length &&
                old.Name == range.Name && old.TimelineClipId == range.ClipId) continue;
            var info = new BcrdtMap();
            info.Set("name", range.Name);
            if (range.ClipId is Guid clipId) info.Set("timelineClipId", clipId.ToString("D"));
            info.Set("quote", Text.ToString().Substring(range.Start, range.Length));
            info.Set("start", BcrdtRelativePosition.FromIndex(Text, range.Start, association: 1).Encode());
            info.Set("end", BcrdtRelativePosition.FromIndex(Text, range.Start + range.Length, association: -1).Encode());
            Links.Set(range.Id, info);
        }
    }

    public void Detach(string linkId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(linkId);
        using var change = document.BeginTransaction();
        if (!Links.ContainsKey(linkId)) return;
        var name = Links.Get<BcrdtMap>(linkId)?.Get<string>("name");
        Links.Delete(linkId);
        session?.Record("Unlink clip", name);
    }

    public void Append(string markdown)
    {
        if (markdown.Length == 0) return;
        using var change = document.BeginTransaction();
        Text.Append(markdown);
        session?.Record("Appended to script");
    }

    public void ReplaceUnique(string target, string replacement)
    {
        using var change = document.BeginTransaction();
        var index = FindUnique(target);
        if (!string.Equals(target, replacement, StringComparison.Ordinal))
            Edit(index, target.Length, replacement);
    }

    public string AttachUnique(string target, string clipName)
    {
        using var change = document.BeginTransaction();
        return Attach(FindUnique(target), target.Length, clipName);
    }

    private int FindUnique(string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        var text = Text.ToString();
        var index = text.IndexOf(target, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException("The selected text was not found.");
        if (text.IndexOf(target, index + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("The selected text is ambiguous. Select a longer, unique passage.");
        return index;
    }

    public IReadOnlyList<ClipLink> Clips() => document.Transact(_ =>
    {
        var script = Text.ToString();
        var result = new List<ClipLink>();
        foreach (var (id, value) in Links)
        {
            if (value is not BcrdtMap info || info.Get<string>("name") is not { } name) continue;
            var clipId = Guid.TryParse(info.Get<string>("timelineClipId"), out var parsedId) ? parsedId : (Guid?)null;
            var start = Resolve(info, "start");
            var end = Resolve(info, "end");
            if (start is int first && end is int last && first >= 0 && first < last && last <= script.Length)
            {
                result.Add(new ClipLink(id, name, first, last - first, script[first..last], clipId));
            }
            else
            {
                result.Add(new ClipLink(id, name, null, 0, info.Get<string>("quote") ?? "", clipId));
            }
        }
        return result.OrderBy(clip => clip.Start ?? int.MaxValue).ThenBy(clip => clip.Id, StringComparer.Ordinal).ToArray();
    });

    private int? Resolve(BcrdtMap clip, string key)
    {
        if (clip.Get(key) is not byte[] data) return null;
        try
        {
            var resolved = BcrdtRelativePosition.Decode(data).Resolve(document);
            return resolved?.Type == Text ? resolved?.Index : null;
        }
        catch (Exception exception) when (exception is FormatException or IOException or ArgumentException or OverflowException)
        {
            return null;
        }
    }
}

public sealed record ClipLink(string Id, string Name, int? Start, int Length, string Quote, Guid? TimelineClipId = null);
