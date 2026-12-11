using Bit.Bcrdt;

namespace AnimaStory;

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

    public string Attach(int start, int length, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var change = document.BeginTransaction();
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, Text.Count - length);

        var id = Guid.NewGuid().ToString("N");
        var clip = new BcrdtMap();
        clip.Set("name", name.Trim());
        clip.Set("quote", Text.ToString().Substring(start, length));
        clip.Set("start", BcrdtRelativePosition.FromIndex(Text, start, association: 1).Encode());
        clip.Set("end", BcrdtRelativePosition.FromIndex(Text, start + length, association: -1).Encode());
        Links.Set(id, clip);
        session?.Record("Linked clip to script", name.Trim());
        return id;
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
            var start = Resolve(info, "start");
            var end = Resolve(info, "end");
            if (start is int first && end is int last && first >= 0 && first < last && last <= script.Length)
            {
                result.Add(new ClipLink(id, name, first, last - first, script[first..last]));
            }
            else
            {
                result.Add(new ClipLink(id, name, null, 0, info.Get<string>("quote") ?? ""));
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

public sealed record ClipLink(string Id, string Name, int? Start, int Length, string Quote);
