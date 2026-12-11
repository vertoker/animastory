using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AnimaStory;

internal sealed class MarkdownView
{
    private readonly List<Span> hidden = [];
    private readonly List<Span> styled = [];
    private IReadOnlyList<ClipLink> clips = [];

    public MarkdownView(TextView view)
    {
        View = view;
        View.ElementGenerators.Add(new Markers(this));
        View.LineTransformers.Add(new Formatting(this));
    }

    private TextView View { get; }
    public bool Preview { get; set; }
    public bool Reading { get; set; }
    public int ActiveLine { get; set; } = 1;

    public void Update(string markdown, IReadOnlyList<ClipLink> links)
    {
        hidden.Clear();
        styled.Clear();
        clips = links;
        if (Preview)
        {
            var syntax = Markdown.Parse(markdown);
            foreach (var heading in syntax.Descendants<HeadingBlock>())
            {
                var start = heading.Span.Start;
                if (start < markdown.Length && markdown[start] == '#')
                {
                    var prefixEnd = start + heading.Level;
                    while (prefixEnd < markdown.Length && markdown[prefixEnd] is ' ' or '\t') prefixEnd++;
                    hidden.Add(new Span(start, prefixEnd));
                }
                styled.Add(new Span(start, heading.Span.End + 1, heading.Level + 2));
            }

            foreach (var emphasis in syntax.Descendants<EmphasisInline>())
            {
                var count = emphasis.DelimiterCount;
                var start = emphasis.Span.Start;
                var end = emphasis.Span.End + 1;
                if (count < 1 || start < 0 || end <= start + count * 2 || end > markdown.Length) continue;
                hidden.Add(new Span(start, start + count));
                hidden.Add(new Span(end - count, end));
                styled.Add(new Span(start + count, end - count, count == 1 ? 1 : 2));
            }
            hidden.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        View.Redraw();
    }

    private readonly record struct Span(int Start, int End, int Style = 0);

    private sealed class Markers(MarkdownView owner) : VisualLineElementGenerator
    {
        public override int GetFirstInterestedOffset(int startOffset)
        {
            if (!owner.Preview || (!owner.Reading && CurrentContext.VisualLine.FirstDocumentLine.LineNumber == owner.ActiveLine))
                return -1;

            var lineEnd = CurrentContext.VisualLine.FirstDocumentLine.EndOffset;
            foreach (var span in owner.hidden)
            {
                if (span.Start >= startOffset && span.End <= lineEnd) return span.Start;
            }
            return -1;
        }

        public override VisualLineElement ConstructElement(int offset)
        {
            var span = owner.hidden.First(item => item.Start == offset);
            return new FormattedTextElement("\u200B", span.End - span.Start);
        }
    }

    private sealed class Formatting(MarkdownView owner) : DocumentColorizingTransformer
    {
        private static readonly IBrush ClipHighlight = new SolidColorBrush(Color.Parse("#4447C884"));

        protected override void ColorizeLine(DocumentLine line)
        {
            foreach (var span in owner.styled)
            {
                var start = Math.Max(line.Offset, span.Start);
                var end = Math.Min(line.EndOffset, span.End);
                if (start >= end) continue;
                ChangeLinePart(start, end, element =>
                {
                    var properties = element.TextRunProperties;
                    var typeface = properties.Typeface;
                    properties.SetTypeface(new Typeface(typeface.FontFamily,
                        span.Style == 1 ? FontStyle.Italic : typeface.Style,
                        span.Style > 1 ? FontWeight.SemiBold : typeface.Weight));
                    if (span.Style > 2)
                        properties.SetFontRenderingEmSize(properties.FontRenderingEmSize + (9 - span.Style) * 2);
                });
            }

            foreach (var clip in owner.clips)
            {
                if (clip.Start is not int offset) continue;
                var start = Math.Max(line.Offset, offset);
                var end = Math.Min(line.EndOffset, offset + clip.Length);
                if (start < end)
                    ChangeLinePart(start, end, element => element.TextRunProperties.SetBackgroundBrush(ClipHighlight));
            }
        }
    }
}
