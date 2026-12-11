using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AnimaStory;

internal sealed partial class MarkdownView
{
    private readonly List<TableDelimiter> tableDelimiters = [];

    private void ClearTables()
    {
        foreach (var table in tableDelimiters) table.Section?.Uncollapse();
        tableDelimiters.Clear();
    }

    private void RenderTable(TextDocument doc, Table table)
    {
        var rows = table.OfType<TableRow>().ToArray();
        if (rows.Length == 0) return;
        var count = rows.Max(row => row.Count);
        if (count == 0) return;
        var first = doc.GetLineByOffset(table.Span.Start);
        var last = doc.GetLineByOffset(table.Span.End);
        if (first != last && first.NextLine is { } second)
            tableDelimiters.Add(new TableDelimiter(table, second, last));
        foreach (var row in rows)
        {
            var line = doc.GetLineByOffset(row.Span.Start);
            var markup = Markup(line);
            markup.Table = table;
        }
        var header = Markup(first);
        header.Parts.Clear();
        header.Parts.Add(new Part(first.Offset, last.EndOffset, "", () => TableView(rows, count)));
    }

    private Control TableView(TableRow[] rows, int columns)
    {
        var width = Math.Max(0, Math.Min(View.Bounds.Width - 10, columns * (compact ? 160 : 210)));
        var grid = new Grid { Width = width };
        for (var index = 0; index < columns; index++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddCells(grid, rows[rowIndex], rowIndex, columns, rowIndex == rows.Length - 1);
        }
        return grid;
    }

    private void AddCells(Grid grid, TableRow row, int rowIndex, int columns, bool last)
    {
        var cells = row.OfType<TableCell>().ToArray();
        for (var index = 0; index < columns; index++)
        {
            var cell = new TextBlock
            {
                FontSize = editor.FontSize * .89,
                Foreground = EditorTheme.Text,
                FontWeight = row.IsHeader ? FontWeight.SemiBold : FontWeight.Normal,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 3)
            };
            var offset = row.Span.Start;
            if (index < cells.Length)
            {
                if (cells[index].Span.Start >= offset) offset = cells[index].Span.Start;
                foreach (var paragraph in cells[index].Descendants<ParagraphBlock>())
                    if (paragraph.Inline is { } inline) AppendInlines(cell.Inlines!, inline);
            }
            var border = new Border
            {
                Background = row.IsHeader ? EditorTheme.Surface : EditorTheme.Lane,
                BorderBrush = EditorTheme.Frame,
                BorderThickness = new Thickness(1, rowIndex == 0 ? 1 : 0, index == columns - 1 ? 1 : 0, last ? 1 : 0.6),
                Child = cell
            };
            if (!Reading)
                border.PointerReleased += (_, args) =>
                {
                    if (editor.IsReadOnly || offset > editor.Document.TextLength) return;
                    args.Handled = true;
                    editor.CaretOffset = offset;
                    editor.Focus();
                    Redraw();
                };
            Grid.SetRow(border, rowIndex);
            Grid.SetColumn(border, index);
            grid.Children.Add(border);
        }
    }

    private static void AppendInlines(InlineCollection target, ContainerInline container)
    {
        foreach (var item in container)
        {
            if (item is LiteralInline literal) target.Add(new Run(literal.Content.ToString()));
            else if (item is CodeInline code)
                target.Add(new Run(code.Content) { FontFamily = new FontFamily("monospace"), Background = EditorTheme.Surface });
            else if (item is HtmlEntityInline entity) target.Add(new Run(entity.Transcoded.ToString()));
            else if (item is LineBreakInline) target.Add(new LineBreak());
            else if (item is ContainerInline children)
            {
                var span = new Avalonia.Controls.Documents.Span();
                if (item is EmphasisInline emphasis)
                {
                    var look = Emphasis(emphasis);
                    if (look.Bold) span.FontWeight = FontWeight.Bold;
                    if (look.Italic) span.FontStyle = FontStyle.Italic;
                    if (look.Struck) span.TextDecorations = TextDecorations.Strikethrough;
                    if (look.Fill is { } fill) span.Background = fill;
                }
                else if (item is LinkInline)
                {
                    span.Foreground = LinkColor;
                    span.TextDecorations = TextDecorations.Underline;
                }
                AppendInlines(span.Inlines, children);
                target.Add(span);
            }
        }
    }

    public bool TableKey(DocumentLine current, int offset, Key key, bool backward)
    {
        if (key == Key.Enter && backward) return false;
        var doc = editor.Document;
        var table = Parse(doc.Text).Descendants<Table>().FirstOrDefault(candidate =>
            candidate.Span.Start <= offset && offset <= candidate.Span.End + 1);
        if (table is null) return false;
        var first = doc.GetLineByOffset(table.Span.Start);
        var last = doc.GetLineByOffset(table.Span.End);
        var delimiter = first.NextLine;
        var rowCells = ReadCells(doc.GetText(current));
        if (rowCells.Count == 0) return false;

        var rowNumber = current.LineNumber;
        var column = rowCells.FindLastIndex(cell => current.Offset + cell.Start <= offset);
        column = Math.Max(0, column);
        if (key == Key.Tab)
        {
            column += backward ? -1 : 1;
            if (column < 0)
            {
                if (current == first) return true;
                rowNumber -= current.PreviousLine == delimiter ? 2 : 1;
                column = ReadCells(doc.GetText(doc.GetLineByNumber(rowNumber))).Count - 1;
            }
            else if (column >= rowCells.Count)
            {
                rowNumber += current.NextLine == delimiter ? 2 : 1;
                column = 0;
            }
        }
        else
        {
            rowNumber += current.NextLine == delimiter ? 2 : 1;
            column = 0;
        }

        // Rewrite only if normalization changed the table. Preserve its original line endings and cell contents.
        var text = new System.Text.StringBuilder();
        var caret = -1;
        var columnCount = Math.Max(rowCells.Count, table.ColumnDefinitions.Count);
        var newline = first.DelimiterLength == 0 ? "\n" : doc.GetText(first.EndOffset, first.DelimiterLength);
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
        {
            if (line != first) text.Append(doc.GetText(line.PreviousLine!.EndOffset, line.PreviousLine.DelimiterLength));
            var cells = ReadCells(doc.GetText(line));
            AppendRow(cells.Select(cell => cell.Value).ToArray(), line.LineNumber == rowNumber);
        }
        if (rowNumber > last.LineNumber)
        {
            text.Append(newline);
            AppendRow(new string[columnCount], true);
        }
        if (caret < 0) return true;
        var updated = text.ToString();
        if (doc.GetText(first.Offset, last.EndOffset - first.Offset) != updated)
            doc.Replace(first.Offset, last.EndOffset - first.Offset, updated);
        editor.CaretOffset = first.Offset + caret;
        return true;

        void AppendRow(string[] values, bool target)
        {
            text.Append('|');
            for (var index = 0; index < values.Length; index++)
            {
                text.Append(' ');
                if (target && index == Math.Min(column, values.Length - 1)) caret = text.Length;
                text.Append(values[index]).Append(" |");
            }
        }
    }

    private static List<Cell> ReadCells(string line)
    {
        var cells = new List<Cell>();
        var start = 0;
        var escaped = false;
        for (var index = 0; index < line.Length; index++)
        {
            var ch = line[index];
            if (ch == '|' && !escaped)
            {
                if (start > 0 || !string.IsNullOrWhiteSpace(line[..index])) Add(start, index);
                start = index + 1;
            }
            escaped = ch == '\\' && !escaped;
        }
        if (start > 0 && !string.IsNullOrWhiteSpace(line[start..])) Add(start, line.Length);
        return cells;

        void Add(int from, int to)
        {
            while (from < to && char.IsWhiteSpace(line[from])) from++;
            cells.Add(new Cell(from, line[from..to].TrimEnd()));
        }
    }

    private readonly record struct Cell(int Start, string Value);

    private sealed record TableDelimiter(Table Table, DocumentLine Start, DocumentLine End)
    {
        public CollapsedLineSection? Section { get; set; }
    }
}
