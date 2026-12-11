using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AnimaStory;

internal sealed partial class MarkdownView
{
    private void RenderInlines(MarkdownDocument parsed, string source, int offset)
    {
        foreach (var emphasis in parsed.Descendants<EmphasisInline>())
        {
            var count = emphasis.DelimiterCount;
            var start = emphasis.Span.Start;
            var end = emphasis.Span.End + 1;
            if (count < 1 || start < 0 || end <= start + count * 2 || end > source.Length) continue;
            Replace(offset + start, offset + start + count);
            Replace(offset + end - count, offset + end);
            Style(offset + start + count, offset + end - count, Emphasis(emphasis));
        }

        foreach (var code in parsed.Descendants<CodeInline>())
        {
            var start = code.Span.Start;
            var end = code.Span.End + 1;
            var ticks = 0;
            while (start + ticks < end && source[start + ticks] == '`') ticks++;
            if (ticks == 0 || end - start <= ticks * 2) continue;
            Replace(offset + start, offset + start + ticks);
            Replace(offset + end - ticks, offset + end);
            Style(offset + start + ticks, offset + end - ticks, new Look(Mono: true, Fill: EditorTheme.Surface));
        }
    }
}
