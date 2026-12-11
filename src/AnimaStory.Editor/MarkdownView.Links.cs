using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit.Document;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AnimaStory;

internal sealed partial class MarkdownView
{
    private readonly Dictionary<int, List<ScriptLink>> destinations = [];
    private (IPointer Pointer, Point Point, ScriptLink Link)? pressedLink;

    public event Action<string>? LinkInvoked;

    private void TrackLinks()
    {
        editor.TextArea.AddHandler(InputElement.PointerPressedEvent, OnLinkPressed, RoutingStrategies.Tunnel);
        editor.TextArea.AddHandler(InputElement.PointerReleasedEvent, OnLinkReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnLinkPressed(object? sender, PointerPressedEventArgs args)
    {
        pressedLink = null;
        if (!Preview || !args.GetCurrentPoint(View).Properties.IsLeftButtonPressed ||
            (!Reading && args.Pointer.Type != PointerType.Touch &&
            (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0)) return;
        var point = args.GetPosition(View);
        if (!new Rect(View.Bounds.Size).Contains(point) || View.GetPositionFloor(point + View.ScrollOffset) is not { } position ||
            !destinations.TryGetValue(position.Line, out var links)) return;
        var offset = editor.Document.GetOffset(position.Location);
        if (links.Find(link => offset >= link.Start && offset < link.End) is not { } target) return;
        if (View.GetVisualLine(position.Line) is { } line &&
            position.VisualColumn >= line.VisualLength && offset == line.LastDocumentLine.EndOffset) return;
        pressedLink = (args.Pointer, point, target);
        if (args.Pointer.Type != PointerType.Touch) args.Handled = true;
    }

    private void OnLinkReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (pressedLink is not { } pressed || pressed.Pointer != args.Pointer) return;
        pressedLink = null;
        var delta = args.GetPosition(View) - pressed.Point;
        if (Math.Abs(delta.X) > 7 || Math.Abs(delta.Y) > 7) return;
        args.Handled = true;
        LinkInvoked?.Invoke(pressed.Link.Target);
    }

    public int? FindHeading(string name)
    {
        var normalized = HeadingKey(name);
        if (normalized.Length == 0) return null;
        foreach (var heading in Parse(editor.Text).Descendants<HeadingBlock>())
        {
            if (heading.Inline is null) continue;
            var text = string.Concat(heading.Inline.Descendants<LiteralInline>().Select(item => item.Content.ToString()));
            if (HeadingKey(text) == normalized) return heading.Span.Start;
        }
        return null;
    }

    private static string HeadingKey(string name) =>
        string.Join('-', name.Normalize().Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private void AddLink(int start, int end, string target)
    {
        if (start < 0 || end <= start || end > editor.Document.TextLength) return;
        Style(start, end, new Look(Underlined: true, Color: LinkColor));
        if (string.IsNullOrWhiteSpace(target)) return;
        for (var line = editor.Document.GetLineByOffset(start); line is not null && line.Offset < end; line = line.NextLine)
        {
            if (!destinations.TryGetValue(line.LineNumber, out var links)) destinations[line.LineNumber] = links = [];
            links.Add(new ScriptLink(start, end, target));
        }
    }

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

        foreach (var link in parsed.Descendants<LinkInline>().Where(link => !link.IsImage))
        {
            var start = link.Span.Start;
            var end = link.Span.End + 1;
            if (link.FirstChild is not { } first || link.LastChild is not { } last || end > source.Length ||
                first.Span.Start <= start || last.Span.End >= end) continue;
            Replace(offset + start, offset + first.Span.Start);
            Replace(offset + last.Span.End + 1, offset + end);
            AddLink(offset + first.Span.Start, offset + last.Span.End + 1, link.Url ?? "");
        }

        foreach (var paragraph in parsed.Descendants<ParagraphBlock>())
        {
            var span = paragraph.Span;
            if (span.Length < 4 || span.Start < 0 || span.End >= source.Length) continue;
            var literalMarkup = paragraph.Descendants<Markdig.Syntax.Inlines.Inline>()
                .Where(inline => inline is CodeInline or LinkInline).Select(inline => inline.Span).ToArray();
            foreach (System.Text.RegularExpressions.Match match in WikiLink.Matches(source.Substring(span.Start, span.Length)))
            {
                var label = match.Groups["label"].Success ? match.Groups["label"] : match.Groups["target"];
                if (literalMarkup.Any(inline => inline.Start < span.Start + match.Index + match.Length &&
                    inline.End >= span.Start + match.Index)) continue;
                var start = span.Start + offset;
                Replace(start + match.Index, start + label.Index);
                Replace(start + label.Index + label.Length, start + match.Index + match.Length);
                AddLink(start + label.Index, start + label.Index + label.Length, match.Groups["target"].Value);
            }
        }
    }

    private sealed record ScriptLink(int Start, int End, string Target);
}
