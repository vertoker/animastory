using System.Text.Json;
using System.Text.RegularExpressions;

namespace Animastory;

internal readonly record struct SpokenWord(int Offset, int Length, long StartMs);

internal static partial class NarrationTiming
{
    internal static string Folder => Path.Combine(AppData.Root, "word-timing");
    internal sealed record Alignment(string[] Words, long[] Starts);

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{M}\p{N}]*")]
    private static partial Regex Words();

    internal static async Task<Alignment?> ReadAsync(string hash)
    {
        if (!MediaTransfer.IsHash(hash)) return null;
        try
        {
            await using var file = File.OpenRead(Path.Combine(Folder, hash + ".json"));
            if (file.Length > 2_000_000) return null;
            return await JsonSerializer.DeserializeAsync<Alignment>(file, JsonSerializerOptions.Web);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static SpokenWord[] Map(string quote, long durationMs, Alignment? alignment, float[]? peaks)
    {
        var words = Words().Matches(quote);
        if (words.Count == 0 || durationMs <= 0) return [];
        var result = new SpokenWord[words.Count];
        if (alignment is { Words: not null, Starts: not null } &&
            alignment.Words.Length == words.Count && alignment.Starts.Length == words.Count)
        {
            for (var i = 0; i < words.Count; i++)
            {
                var t = alignment.Starts[i];
                var word = words[i];
                if (word.Value.Replace("\u0301", "") != alignment.Words[i] ||
                    t < 0 || t >= durationMs || (i > 0 && t < result[i - 1].StartMs)) break;
                result[i] = new SpokenWord(word.Index, word.Length, t);
                if (i + 1 == words.Count) return result;
            }
        }

        // Old recordings and changed scripts have no reliable alignment. Spread words
        // over voiced bins, leaving quiet stretches with the preceding word.
        var threshold = peaks is { Length: > 0 } ? peaks.Max() * .025f : 0;
        var voiced = threshold > 0 ? Enumerable.Range(0, peaks!.Length).Where(i => peaks[i] >= threshold).ToArray() : [];
        var weights = new int[words.Count];
        long total = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            var end = word.Index + word.Length;
            var until = i + 1 < words.Count ? words[i + 1].Index : quote.Length;
            var gap = quote.AsSpan(end, until - end);
            var pause = voiced.Length != 0 ? 0 : gap.Contains('…') || gap.IndexOf("...") >= 0 ? 8 :
                gap.IndexOfAny(".?!") >= 0 ? 4 : gap.Contains(',') ? 2 : 0;
            weights[i] = word.Length + 2 + pause;
            total += weights[i];
        }
        long weight = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var fraction = (double)weight / total;
            var time = voiced.Length < words.Count ? (long)(durationMs * fraction) :
                durationMs * voiced[(int)(voiced.Length * fraction)] / peaks!.Length;
            result[i] = new SpokenWord(words[i].Index, words[i].Length, time);
            weight += weights[i];
        }
        return result;
    }

    internal static SpokenWord? At(SpokenWord[] words, long sourceMs)
    {
        var left = 0;
        var right = words.Length;
        while (left < right)
        {
            var mid = (left + right) / 2;
            if (words[mid].StartMs <= sourceMs) left = mid + 1;
            else right = mid;
        }
        return left == 0 ? null : words[left - 1];
    }
}
