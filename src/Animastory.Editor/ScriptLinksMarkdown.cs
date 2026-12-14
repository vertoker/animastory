using System.Text;
using System.Net;
using System.Text.RegularExpressions;

namespace Animastory;

// Boundaries and definitions are HTML comments, keeping Markdown and narration unchanged.
internal static class ScriptLinksMarkdown
{
    private static readonly Regex Token = new(@"<!--(?:a:(?<open>[0-9a-f]{8,32})|/a:(?<close>[0-9a-f]{8,32})|animastory:(?<id>[0-9a-f]{32}):(?<clip>[0-9a-f-]{36}|none):(?<name>[^\r\n]*?))-->", RegexOptions.Compiled);
    internal sealed record Range(string Id, string Name, Guid? ClipId, int Start, int Length);
    internal sealed record Parsed(string Text, IReadOnlyList<Range> Ranges, int[] Offsets, bool Valid, int DefinitionStart);

    internal static string Write(string text, IEnumerable<ClipLink> links)
    {
        var valid = links.Where(x => x.Start is int start && start >= 0 && x.Length > 0 && start + x.Length <= text.Length).ToArray();
        var points = new SortedDictionary<int, List<string>>();
        void Add(int offset, string value) { if (!points.TryGetValue(offset, out var list)) points[offset] = list = []; list.Add(value); }
        foreach (var link in valid)
        {
            var size = 8;
            while (size < link.Id.Length && valid.Any(other => other.Id != link.Id && other.Id.StartsWith(link.Id[..size], StringComparison.Ordinal))) size++;
            var key = link.Id[..size];
            Add(link.Start!.Value, $"<!--a:{key}-->");
            Add(link.Start.Value + link.Length, $"<!--/a:{key}-->");
        }
        var output = new StringBuilder();
        for (var i = 0; i <= text.Length; i++)
        {
            if (points.TryGetValue(i, out var markers)) foreach (var marker in markers.Order(StringComparer.Ordinal)) output.Append(marker);
            if (i < text.Length) output.Append(text[i]);
        }
        foreach (var link in valid.OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var name = WebUtility.HtmlEncode(link.Name).Replace("--", "&#45;&#45;").Replace("\r", "&#13;").Replace("\n", "&#10;");
            output.Append($"<!--animastory:{link.Id}:{link.TimelineClipId?.ToString("D") ?? "none"}:{name}-->");
        }
        return output.ToString();
    }

    internal static Parsed Read(string source)
    {
        var tokens = Token.Matches(source).Cast<Match>().ToArray();
        var definitions = new Dictionary<string, (string Name, Guid? Clip)>();
        var definitionsValid = true;
        foreach (var match in tokens.Where(match => match.Groups["id"].Success))
        {
            var name = WebUtility.HtmlDecode(match.Groups["name"].Value);
            var clipText = match.Groups["clip"].Value;
            if (string.IsNullOrWhiteSpace(name) || (clipText != "none" && (!Guid.TryParseExact(clipText, "D", out var parsedClip) || parsedClip == Guid.Empty)))
                definitionsValid = false;
            else if (!definitions.TryAdd(match.Groups["id"].Value, (name, clipText == "none" ? null : Guid.ParseExact(clipText, "D"))))
                definitionsValid = false;
        }
        var text = new StringBuilder();
        var offsets = new int[source.Length + 1];
        var starts = new Dictionary<string, int>();
        var ranges = new List<Range>();
        var position = 0;
        var valid = definitionsValid && Regex.Matches(source, @"<!--(?:/?a:|animastory:)").Count == tokens.Length;
        var used = new HashSet<string>();
        foreach (var match in tokens)
        {
            while (position < match.Index) { offsets[position] = text.Length; text.Append(source[position++]); }
            for (var i = match.Index; i < match.Index + match.Length; i++) offsets[i] = text.Length;
            position = match.Index + match.Length;
            var open = match.Groups["open"].Value;
            var close = match.Groups["close"].Value;
            if (open.Length > 0) { if (!starts.TryAdd(open, text.Length)) valid = false; }
            else if (close.Length > 0 && starts.Remove(close, out var start) && text.Length > start)
            {
                var matches = definitions.Where(item => item.Key.StartsWith(close, StringComparison.Ordinal)).ToArray();
                if (matches.Length == 1 && used.Add(matches[0].Key)) ranges.Add(new Range(matches[0].Key, matches[0].Value.Name, matches[0].Value.Clip, start, text.Length - start));
                else valid = false;
            }
            else if (close.Length > 0) valid = false;
        }
        valid &= starts.Count == 0 && used.Count == definitions.Count;
        while (position < source.Length) { offsets[position] = text.Length; text.Append(source[position++]); }
        offsets[source.Length] = text.Length;
        return new Parsed(text.ToString(), ranges, offsets, valid, tokens.FirstOrDefault(token => token.Groups["id"].Success)?.Index ?? source.Length);
    }

    internal static string SelectedText(string source, int start, int length)
    {
        var parsed = Read(source);
        var first = parsed.Offsets[start];
        var last = parsed.Offsets[start + length];
        return parsed.Text[first..last];
    }

    internal static int SourceOffset(Parsed parsed, int plainOffset)
    {
        plainOffset = Math.Clamp(plainOffset, 0, parsed.Text.Length);
        var i = Array.LastIndexOf(parsed.Offsets, plainOffset, parsed.DefinitionStart);
        return i < 0 ? 0 : i;
    }
}
