using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Animastory;

internal sealed partial class MarkdownView
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough | EmphasisExtraOptions.Marked).Build();
    private static readonly Regex ListMarker = new(@"^[ \t]*(?:[-+*]|\d+\.)[ \t]+(?<task>\[[ xX]\])?");
    private static readonly Regex AlertMarker = new(@"^[ \t]*>[ \t]*\[!(?<kind>[\w-]+)\][+-]?[ \t]*(?<title>.*)$");
    private static readonly Regex QuoteMarker = new(@"^[ \t]*>[ \t]?");
    private static readonly TextDecoration ClipUnderline = new()
    {
        Location = TextDecorationLocation.Underline, Stroke = EditorTheme.Accent,
        StrokeDashArray = [2, 2], StrokeThickness = 1
    };
    private static readonly IBrush Highlight = Brush.Parse("#554D35");
    private readonly Dictionary<int, LineMarkup> lines = [];
    private readonly TextEditor editor;
    private readonly bool compact;
    private string? parsedSource;
    private MarkdownDocument? syntax;
    private ITextSourceVersion? markupVersion;
    private IReadOnlyList<ClipLink> clips = [];
    private readonly LinkMargin linkMargin;

    public MarkdownView(TextEditor editor, bool compact)
    {
        this.editor = editor;
        this.compact = compact;
        View.ElementGenerators.Add(new Markers(this));
        View.LineTransformers.Add(new Formatting(this));
        View.BackgroundRenderers.Add(new BlockBackground(this));
        linkMargin = new LinkMargin(this) { IsHitTestVisible = false, IsVisible = false, Width = 10, ClipToBounds = true };
        editor.TextArea.LeftMargins.Add(linkMargin);
        View.VisualLinesChanged += (_, _) => linkMargin.InvalidateVisual();
        View.ScrollOffsetChanged += (_, _) => linkMargin.InvalidateVisual();
        editor.TextArea.GotFocus += (_, _) => Redraw();
        editor.TextArea.LostFocus += (_, _) => Dispatcher.UIThread.Post(Redraw);
        View.SizeChanged += (_, args) =>
        {
            if (Preview && Math.Abs(args.NewSize.Width - args.PreviousSize.Width) > 1)
                Dispatcher.UIThread.Post(View.Redraw);
        };
    }

    private TextView View => editor.TextArea.TextView;
    private bool HasCurrentMarkup => markupVersion is not null && ReferenceEquals(markupVersion, editor.Document.Version);
    public bool Preview { get; set; }
    public bool Reading { get; set; }
    public int ActiveLine { get; set; } = 1;

    private MarkdownDocument Parse(string text)
    {
        if (syntax is not null && text == parsedSource) return syntax;
        parsedSource = text;
        return syntax = Markdown.Parse(text, Pipeline);
    }

    public bool IsCodeLine(DocumentLine line) => Parse(editor.Document.Text).Descendants<CodeBlock>()
        .Any(block => block.Span.Start <= line.EndOffset && line.Offset <= block.Span.End);

    public (int Start, int End)? LinkBlock(string text, int caret)
    {
        var block = Parse(text).Descendants<LeafBlock>().FirstOrDefault(leaf =>
            leaf is ParagraphBlock or HeadingBlock && leaf.Span.Start <= caret && caret <= leaf.Span.End + 1);
        return block is null ? null : (block.Span.Start, block.Span.End + 1);
    }

    internal sealed record Heading(int Offset, int Level, string Text);

    public Heading[] ReadHeadings(string text)
    {
        var headings = new List<Heading>();
        foreach (var heading in Parse(text).Descendants<HeadingBlock>())
        {
            if (heading.Inline is not { } content) continue;
            var label = new StringBuilder();
            foreach (var inline in content.Descendants<LeafInline>())
                label.Append(inline switch
                {
                    LiteralInline literal => literal.Content.ToString(),
                    CodeInline code => code.Content,
                    HtmlEntityInline entity => entity.Transcoded.ToString(),
                    AutolinkInline link => link.Url,
                    LineBreakInline => " ",
                    _ => null
                });
            var title = label.ToString().Trim();
            if (title.Length != 0) headings.Add(new Heading(heading.Span.Start, heading.Level, title));
        }
        return headings.ToArray();
    }

    public void Update(string markdown, IReadOnlyList<ClipLink> links)
    {
        markupVersion = null;
        ClearTables();
        lines.Clear();
        clips = links;
        linkMargin.IsVisible = Preview && clips.Count != 0;
        linkMargin.InvalidateVisual();
        if (Preview && editor.Document is { } doc)
        {
            var parsed = Parse(markdown);
            foreach (var heading in parsed.Descendants<HeadingBlock>())
            {
                var start = heading.Span.Start;
                if (start < markdown.Length && markdown[start] == '#')
                {
                    var prefixEnd = start + heading.Level;
                    while (prefixEnd < markdown.Length && markdown[prefixEnd] is ' ' or '\t') prefixEnd++;
                    Replace(start, prefixEnd);
                }
                Style(heading.Span.Start, heading.Span.End + 1, new Look(Bold: true, Size: Math.Max(0, 12 - heading.Level * 2)));
            }

            RenderInlines(parsed, markdown, 0);

            foreach (var item in parsed.Descendants<ListItemBlock>())
                RenderList(doc, doc.GetLineByOffset(item.Span.Start));
            foreach (var quote in parsed.Descendants<QuoteBlock>()) RenderQuote(doc, quote);
            foreach (var code in parsed.Descendants<FencedCodeBlock>()) RenderFence(doc, code);
            foreach (var table in parsed.Descendants<Table>()) RenderTable(doc, table);
            foreach (var markup in lines.Values) markup.Parts.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        markupVersion = editor.Document.Version;
        Redraw();
    }

    public void Redraw()
    {
        if (!HasCurrentMarkup)
        {
            View.Redraw();
            return;
        }
        foreach (var table in tableDelimiters)
        {
            var raw = IsEditing(table.Table);
            if (raw && table.Section is { } section)
            {
                section.Uncollapse();
                table.Section = null;
            }
            else if (!raw && table.Section is null && !table.Start.IsDeleted && !table.End.IsDeleted)
                table.Section = View.CollapseLines(table.Start, table.End);
        }
        View.Redraw();
    }

    private bool IsEditing(Table table) => !Reading && editor.IsKeyboardFocusWithin &&
        table.Span.Start <= editor.CaretOffset && editor.CaretOffset <= table.Span.End + 1;

    private static Look Emphasis(EmphasisInline emphasis) => emphasis.DelimiterChar switch
    {
        '~' => new Look(Struck: true),
        '=' => new Look(Fill: Highlight),
        _ => new Look(Italic: emphasis.DelimiterCount % 2 == 1, Bold: emphasis.DelimiterCount > 1)
    };

    private void RenderList(TextDocument doc, DocumentLine line)
    {
        var prefix = ListMarker.Match(doc.GetText(line));
        if (!prefix.Success) return;
        var task = prefix.Groups["task"];
        if (task.Success)
        {
            var marker = line.Offset + task.Index;
            var checkedTask = task.Value[1] != ' ';
            var start = line.Offset + doc.GetText(line).TakeWhile(char.IsWhiteSpace).Count();
            Replace(start, marker + 3, control: () =>
            {
                var size = Math.Clamp(editor.FontSize - 1, 13, 22);
                var box = new CheckBox { IsChecked = checkedTask, Classes = { "script-task" },
                    Width = size, Height = size, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0),
                    Focusable = false, IsEnabled = !editor.IsReadOnly };
                AutomationProperties.SetName(box, checkedTask ? "Completed task" : "Incomplete task");
                ToolTip.SetTip(box, EditorStrings.Get(checkedTask ? "Mark incomplete" : "Mark complete"));
                box.IsCheckedChanged += (_, _) =>
                {
                    if (editor.IsReadOnly || editor.Document != doc || marker + 3 > doc.TextLength ||
                        doc.GetText(marker, 3) != task.Value) return;
                    doc.Replace(marker + 1, 1, box.IsChecked == true ? "x" : " ");
                };
                return box;
            });
            if (checkedTask) Style(marker + 3, line.EndOffset, new Look(Struck: true, Color: EditorTheme.Muted));
            return;
        }

        var indent = prefix.Value.TakeWhile(char.IsWhiteSpace).Count();
        if (prefix.Value[indent] is '+' or '-' or '*')
            Replace(line.Offset + indent, line.Offset + prefix.Length, "•  ");
    }

    private void RenderQuote(TextDocument doc, QuoteBlock quote)
    {
        var first = doc.GetLineByOffset(quote.Span.Start);
        var last = doc.GetLineByOffset(quote.Span.End);
        var marker = AlertMarker.Match(doc.GetText(first));
        var skin = marker.Success ? Callout(marker.Groups["kind"].Value) : QuoteSkin;
        var block = new BlockSurface(skin, first.LineNumber);
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
        {
            var prefix = QuoteMarker.Match(doc.GetText(line));
            if (!prefix.Success || doc.GetText(line).AsSpan(prefix.Length).TrimStart().StartsWith(">")) continue;
            Markup(line).Block = block;
            if (line == first && marker.Success)
            {
                Markup(line).Parts.Clear();
                Markup(line).Styles.Clear();
                var title = marker.Groups["title"].Value.Trim();
                Replace(line.Offset, line.EndOffset, control: () =>
                    CalloutTitle(skin, string.IsNullOrEmpty(title) ? Humanize(marker.Groups["kind"].Value) : title));
            }
            else Replace(line.Offset, line.Offset + prefix.Length, "\u2002\u2002");
        }
    }

    private void RenderFence(TextDocument doc, FencedCodeBlock fence)
    {
        var first = doc.GetLineByOffset(fence.Span.Start);
        var last = doc.GetLineByOffset(fence.Span.End);
        var info = fence.Info ?? "";
        var callout = info.StartsWith("ad-", StringComparison.OrdinalIgnoreCase);
        var skin = callout ? Callout(info[3..]) : CodeSkin;
        var block = new BlockSurface(skin, first.LineNumber);
        var bodyStart = first.NextLine?.Offset ?? first.EndOffset;
        var closed = last != first && last.Length > 0 && doc.GetText(last).Trim().All(ch => ch == fence.FencedChar);
        var bodyEnd = closed ? last.Offset : last.EndOffset;
        if (callout && bodyEnd > bodyStart)
        {
            var body = doc.GetText(bodyStart, bodyEnd - bodyStart);
            RenderInlines(Markdown.Parse(body, Pipeline), body, bodyStart);
        }
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
        {
            var markup = Markup(line);
            markup.Block = block;
            if (line == first)
            {
                var title = callout ? Humanize(info[3..]) : string.IsNullOrWhiteSpace(info) ? "Code" : info;
                Replace(line.Offset, line.EndOffset, control: () => CalloutTitle(skin, title));
                continue;
            }
            if (line == last && closed)
                Replace(line.Offset, line.EndOffset);
            else
            {
                var leading = markup.Parts.FindIndex(part => part.Start == line.Offset);
                if (leading < 0) markup.Parts.Add(new Part(line.Offset, line.Offset, "\u2002\u2002", null));
                else markup.Parts[leading] = markup.Parts[leading] with { Text = "\u2002\u2002" };
                if (!callout) Style(line.Offset, line.EndOffset, new Look(Mono: true));
            }
        }
    }

    private static string Humanize(string text) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Replace('-', ' '));

    private Control CalloutTitle(Skin skin, string title) => new TextBlock
    {
        Text = skin.Glyph + "  " + title, FontSize = editor.FontSize * .95, FontWeight = FontWeight.SemiBold,
        Foreground = skin.Stripe, Margin = new Thickness(editor.FontSize, 7, 6, 3),
        MaxWidth = Math.Max(40, View.Bounds.Width - 20), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false
    };

    private static readonly Skin QuoteSkin = new(Brush.Parse("#232323"), EditorTheme.Frame, "›");
    private static readonly Skin CodeSkin = new(Brush.Parse("#232323"), EditorTheme.Muted, "‹›");
    private static readonly Skin AttentionSkin = new(Brush.Parse("#382D24"), Brush.Parse("#E0A970"), "△");
    private static readonly Skin SuccessSkin = new(Brush.Parse("#26342B"), Brush.Parse("#78BE78"), "✓");
    private static readonly Skin NoteSkin = new(Brush.Parse("#25323B"), Brush.Parse("#96CBEF"), "◇");
    private static readonly Skin SummarySkin = new(Brush.Parse("#263438"), Brush.Parse("#90CAD0"), "≡");
    private static readonly Skin QuestionSkin = new(Brush.Parse("#323043"), Brush.Parse("#C3B3E3"), "?");
    private static readonly Skin DangerSkin = new(Brush.Parse("#3D292B"), Brush.Parse("#EF9A9F"), "!");
    private static Skin Callout(string kind) => kind.ToLowerInvariant() switch
    {
        "attention" or "warning" or "caution" or "important" => AttentionSkin,
        "danger" or "error" or "failure" or "bug" or "missing" => DangerSkin,
        "success" or "check" or "done" or "tip" => SuccessSkin,
        "summary" or "abstract" or "tldr" => SummarySkin,
        "question" or "help" or "faq" or "example" => QuestionSkin,
        "quote" or "cite" => QuoteSkin,
        _ => NoteSkin
    };

    private LineMarkup Markup(DocumentLine line)
    {
        if (!lines.TryGetValue(line.LineNumber, out var markup)) lines.Add(line.LineNumber, markup = new());
        return markup;
    }

    private void Replace(int start, int end, string text = "\u200B", Func<Control>? control = null)
    {
        var doc = editor.Document;
        if (start < 0 || end <= start || end > doc.TextLength) return;
        var line = doc.GetLineByOffset(start);
        if (end > line.EndOffset) return;
        var parts = Markup(line).Parts;
        if (parts.Any(part => part.Start < end && start < part.End)) return;
        parts.Add(new Part(start, end, text, control));
    }

    private void Style(int start, int end, Look look)
    {
        var doc = editor.Document;
        if (start < 0 || end <= start || end > doc.TextLength) return;
        for (var line = doc.GetLineByOffset(start); line is not null && line.Offset < end; line = line.NextLine)
            Markup(line).Styles.Add(new StyleSpan(Math.Max(start, line.Offset), Math.Min(end, line.EndOffset), look));
    }

    private bool IsEditing(DocumentLine line) => !Reading && editor.IsKeyboardFocusWithin &&
        (line.LineNumber == ActiveLine || (editor.SelectionLength > 0 &&
            editor.SelectionStart < line.EndOffset && editor.SelectionStart + editor.SelectionLength > line.Offset));

    private sealed class LineMarkup
    {
        public List<Part> Parts { get; } = [];
        public List<StyleSpan> Styles { get; } = [];
        public BlockSurface? Block { get; set; }
        public Table? Table { get; set; }
    }

    private sealed record Skin(IBrush Background, IBrush Stripe, string Glyph);
    private sealed record BlockSurface(Skin Skin, int StartLine);
    private sealed record Part(int Start, int End, string Text, Func<Control>? Control);
    private readonly record struct StyleSpan(int Start, int End, Look Look);
    private readonly record struct Look(bool Italic = false, bool Bold = false, bool Mono = false,
        bool Struck = false, double Size = 0, IBrush? Color = null, IBrush? Fill = null);

    private sealed class Markers(MarkdownView owner) : VisualLineElementGenerator
    {
        private Part? part;

        public override int GetFirstInterestedOffset(int startOffset)
        {
            var line = CurrentContext.VisualLine.FirstDocumentLine;
            part = null;
            if (!owner.Preview || !owner.HasCurrentMarkup || !owner.lines.TryGetValue(line.LineNumber, out var markup)) return -1;
            if (markup.Table is { } table ? owner.IsEditing(table) : owner.IsEditing(line)) return -1;
            part = markup.Parts.Find(candidate => candidate.Start >= startOffset);
            return part?.Start ?? -1;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            if (part is not { } current || current.Start != offset) return null;
            var size = current.End - current.Start;
            return current.Control is { } control ? new InlineObjectElement(size, control()) :
                new FormattedTextElement(current.Text, size);
        }
    }

    private sealed class BlockBackground(MarkdownView owner) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!owner.Preview || !owner.HasCurrentMarkup || !textView.VisualLinesValid) return;
            foreach (var group in textView.VisualLines
                .Select(line => (Line: line, Block: owner.lines.GetValueOrDefault(line.FirstDocumentLine.LineNumber)?.Block))
                .Where(item => item.Block is not null).GroupBy(item => item.Block!))
            {
                var first = group.First().Line;
                var last = group.Last().Line;
                var height = last.VisualTop + last.Height - first.VisualTop;
                var width = Math.Max(0, textView.Bounds.Width - 5);
                var box = new Rect(1, first.VisualTop - textView.VerticalOffset + 1, width, Math.Max(0, height - 2));
                drawingContext.DrawRectangle(group.Key.Skin.Background, null, box, 7, 7);
            }
        }
    }

    // A narrated paragraph commonly has two or three links covering exactly the
    // same text. Mark the paragraph once and reserve underlines for partial ranges.
    private sealed class LinkMargin(MarkdownView owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var view = owner.View;
            if (!owner.HasCurrentMarkup || !view.VisualLinesValid) return;
            foreach (var visual in view.VisualLines)
            {
                var line = visual.FirstDocumentLine;
                if (line.Length == 0 || !owner.clips.Any(link => link.Start is int start &&
                    start <= line.Offset && start + link.Length >= line.EndOffset)) continue;
                var top = visual.VisualTop - view.VerticalOffset;
                context.DrawRectangle(EditorTheme.Accent, null,
                    new Rect(0, top + 3, 2, Math.Max(1, visual.Height - 6)), 1, 1);
            }
        }
    }

    private sealed class Formatting(MarkdownView owner) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (!owner.HasCurrentMarkup) return;
            if (owner.Preview && owner.lines.TryGetValue(line.LineNumber, out var markup))
                foreach (var span in markup.Styles)
                {
                    if (span.Start >= span.End) continue;
                    ChangeLinePart(span.Start, span.End, element =>
                    {
                        var properties = element.TextRunProperties;
                        var typeface = properties.Typeface;
                        var look = span.Look;
                        if (look.Bold || look.Italic || look.Mono)
                            properties.SetTypeface(new Typeface(look.Mono ? new FontFamily("monospace") : typeface.FontFamily,
                                look.Italic ? FontStyle.Italic : typeface.Style, look.Bold ? FontWeight.Bold : typeface.Weight));
                        if (look.Size > 0) properties.SetFontRenderingEmSize(properties.FontRenderingEmSize + look.Size);
                        if (look.Color is { } color) properties.SetForegroundBrush(color);
                        if (look.Fill is { } fill) properties.SetBackgroundBrush(fill);
                        if (look.Struck) properties.SetTextDecorations(TextDecorations.Strikethrough);
                    });
                }

            foreach (var clip in owner.clips)
            {
                if (clip.Start is not int offset) continue;
                var start = Math.Max(line.Offset, offset);
                var end = Math.Min(line.EndOffset, offset + clip.Length);
                if (owner.Preview && start == line.Offset && end == line.EndOffset) continue;
                if (start < end)
                    ChangeLinePart(start, end, element =>
                    {
                        var properties = element.TextRunProperties;
                        var decorations = new TextDecorationCollection(properties.TextDecorations ?? []);
                        if (!decorations.Contains(ClipUnderline)) decorations.Add(ClipUnderline);
                        properties.SetTextDecorations(decorations);
                    });
            }
        }
    }
}
