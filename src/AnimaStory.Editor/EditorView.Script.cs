using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaEdit.Document;

namespace AnimaStory;

public sealed partial class EditorView
{
    private enum ScriptMode { Source, LivePreview, Reading }

    private static readonly Regex ListPrefix = new(@"^(?<indent>[ \t]*)(?<marker>(?:[-+*]|\d+\.)[ \t]+(?:\[[ xX]\][ \t]+)?)");
    private static readonly Regex BlockPrefix = new(@"^(?<indent>[ \t]*)(?:(?:#{1,6}|>|[-+*]|\d+\.)[ \t]+(?:\[[ xX]\][ \t]+)?)?");

    private ScriptMode scriptMode = ScriptMode.LivePreview;
    private Control[] scriptTools = [];
    private Button? scriptClipButton;
    private NumericUpDown? scriptZoom;
    private Button? scriptModeButton;

    private Control BuildScriptPanel()
    {
        script.Padding = new Thickness(compact ? 14 : 22, 14, compact ? 14 : 22, 18);
        script.FontSize = compact ? 15 : 17;
        var modeButton = WorkspaceToolbar.DockButton("Live Preview", EditorIcons.Create(EditorIcon.Edit));
        scriptModeButton = modeButton;
        markdown.LinkInvoked += async value => await FollowScriptLinkAsync(value);
        modeButton.Flyout = Menu(new[] { "Live Preview", "Source", "Reading" }.Select(mode => ActionItem(mode, () =>
        {
            SetScriptMode(mode);
            if (!compact && scriptMode != ScriptMode.Reading) script.Focus();
        })).ToArray());
        var bold = Tool("Bold", EditorIcon.Bold, () => Wrap("**"));
        var italic = Tool("Italic", EditorIcon.Italic, () => Wrap("*"));
        var blocks = WorkspaceToolbar.DockButton("Headings and lists", EditorIcons.Create(EditorIcon.Blocks));
        blocks.Flyout = Menu(ActionItem("Heading 1", () => FormatLines("# ")),
            ActionItem("Heading 2", () => FormatLines("## ")), ActionItem("Heading 3", () => FormatLines("### ")),
            ActionItem("Bulleted list", () => FormatLines("- ")), ActionItem("Numbered list", () => FormatLines("1 ", numbered: true)),
            ActionItem("Task list", () => FormatLines("- [ ] ")), ActionItem("Quote", () => FormatLines("> ")));
        var table = Tool("Insert table", EditorIcon.Table,
            () => InsertTable(replacePipe: false));
        var links = WorkspaceToolbar.DockButton("Insert link", EditorIcons.Create(EditorIcon.Link));
        links.Flyout = Menu(ActionItem("Markdown link", () => Wrap("[", "](https://)", "Link text")),
            ActionItem("Wiki link", () => Wrap("[[", "]]", "Note title")));
        scriptClipButton = WorkspaceToolbar.DockButton("Link clip to selected text",
            EditorIcons.Create(EditorIcon.Clip));
        var clipMenu = Menu();
        clipMenu.Opening += (_, _) => PopulateClipMenu(clipMenu.Items);
        scriptClipButton.Flyout = clipMenu;
        var extras = WorkspaceToolbar.DockButton("More script tools", EditorIcons.Create(EditorIcon.More));
        var callouts = new MenuItem { Header = "Callout" };
        foreach (var kind in new[] { "Note", "Tip", "Attention", "Success", "Summary", "Question", "Example", "Important", "Warning", "Danger", "Quote" })
            callouts.Items.Add(ActionItem(kind, () => InsertCallout(kind.ToLowerInvariant())));
        var extrasMenu = Menu(ActionItem("Highlight", () => Wrap("==")),
            ActionItem("Strikethrough", () => Wrap("~~")), ActionItem("Inline code", () => Wrap("`")),
            ActionItem("Code block", () => InsertBlock("```\n", "\n```", "Code")), callouts,
            ActionItem("Undo", () => { if (!script.IsReadOnly) script.Undo(); script.Focus(); }),
            ActionItem("Redo", () => { if (!script.IsReadOnly) script.Redo(); script.Focus(); }));
        var clipSubmenu = new MenuItem { Header = "Link clip to selected text" };
        extrasMenu.Opening += (_, _) =>
        {
            clipSubmenu.IsEnabled = script.SelectionLength > 0;
            if (clipSubmenu.IsEnabled) PopulateClipMenu(clipSubmenu.Items);
        };
        extrasMenu.Items.Add(clipSubmenu);
        extrasMenu.Items.Add(ActionItem("Insert table", () => InsertTable(replacePipe: false)));
        extrasMenu.Items.Add(ActionItem("Markdown link", () => Wrap("[", "](https://)", "Link text")));
        extrasMenu.Items.Add(ActionItem("Wiki link", () => Wrap("[[", "]]", "Note title")));
        extras.Flyout = extrasMenu;
        scriptTools = [bold, italic, blocks, table, links, extras];
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = compact ? 0 : 2,
            Children = { modeButton, bold, italic, blocks, extras }
        };
        if (!compact)
        {
            bar.Children.Insert(4, table);
            bar.Children.Insert(5, links);
            bar.Children.Insert(6, scriptClipButton);
            foreach (var button in bar.Children.OfType<Button>()) button.MinWidth = button.MinHeight = 38;
        }
        var edge = new Border
        {
            Padding = new Thickness(5, 1),
            BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var scrollTools = new ScrollViewer
        {
                Content = bar, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var zoomControls = BuildScriptZoom();
        zoomControls.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(zoomControls, 1);
        var toolLayout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"), Children = { scrollTools, zoomControls } };
        if (compact)
        {
            edge.SizeChanged += (_, args) =>
            {
                var narrow = args.NewSize.Width < 375;
                Grid.SetColumnSpan(scrollTools, narrow ? 2 : 1);
                Grid.SetColumn(zoomControls, narrow ? 0 : 1);
                Grid.SetColumnSpan(zoomControls, narrow ? 2 : 1);
                Grid.SetRow(zoomControls, narrow ? 1 : 0);
            };
        }
        edge.Child = toolLayout;
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { edge, script } };
        Grid.SetRow(script, 1);
        script.TextArea.AddHandler(KeyDownEvent, ScriptKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return EditorTheme.Card(body, new Thickness(0), radius: 11);
    }

    private Control BuildScriptZoom()
    {
        var down = Tool("Smaller script text", EditorIcon.Minus, () => ChangeScriptZoom(-10));
        var up = Tool("Larger script text", EditorIcon.Add, () => ChangeScriptZoom(10));
        down.MinWidth = up.MinWidth = compact ? 44 : 38;
        down.MinHeight = up.MinHeight = compact ? 44 : 38;
        scriptZoom = new NumericUpDown
        {
            Value = 100, Minimum = 60, Maximum = 180, Increment = 10, FormatString = "0", ShowButtonSpinner = false,
            MinWidth = 0, MinHeight = 0, Width = 36, Height = 28, FontSize = 11, Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(scriptZoom, "Script zoom percent");
        ToolTip.SetTip(scriptZoom, "Script zoom %");
        scriptZoom.ValueChanged += (_, args) =>
        {
            if (args.NewValue is decimal value)
                script.FontSize = (compact ? 15 : 17) * (double)value / 100;
        };
        var unit = EditorTheme.Label("%", 11);
        var zoom = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Margin = new Thickness(4, 0, 0, 0), Children = { down, scriptZoom, unit, up }
        };
        return zoom;
    }

    private void SetScriptMode(string mode)
    {
        scriptMode = mode switch { "Source" => ScriptMode.Source, "Reading" => ScriptMode.Reading, _ => ScriptMode.LivePreview };
        if (scriptModeButton is not { } button) return;
        button.Content = EditorIcons.Create(scriptMode switch
        {
            ScriptMode.Source => EditorIcon.Source,
            ScriptMode.Reading => EditorIcon.Reading,
            _ => EditorIcon.Edit
        });
        AutomationProperties.SetName(button, mode);
        ToolTip.SetTip(button, mode);
        RefreshPreview();
    }

    private async Task FollowScriptLinkAsync(string target)
    {
        try
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" or "mailto"
                && host is not null)
            {
                if (!await host.Launcher.LaunchUriAsync(address)) ShowLinkMessage("No application can open this link.");
                return;
            }

            var split = target.Split('#', 2);
            var path = Uri.UnescapeDataString(split[0]).Trim();
            var heading = split.Length == 2 ? Uri.UnescapeDataString(split[1]).Trim() : "";
            if (path.Length == 0 || path.Equals("script.md", StringComparison.OrdinalIgnoreCase))
            {
                if (heading.Length == 0) JumpToHeading(0);
                else if (markdown.FindHeading(heading) is { } start) JumpToHeading(start);
                else ShowLinkMessage("This heading could not be found.");
                return;
            }
            if (heading.Length == 0 && markdown.FindHeading(path) is { } localStart)
            {
                JumpToHeading(localStart);
                return;
            }

            var project = LocalProjects().FirstOrDefault(item => item.Id.Equals(path, StringComparison.OrdinalIgnoreCase)).Id;
            if (project is not null && !switching)
            {
                if (currentId != project) await OpenFromProjectsAsync(project);
                SelectWorkspace(WorkspaceSection.Script);
                if (heading.Length > 0)
                {
                    if (markdown.FindHeading(heading) is { } destination) JumpToHeading(destination);
                    else ShowLinkMessage("This heading could not be found in the linked project.");
                }
                return;
            }

            if (host is not null && folderLink is { } bookmark)
            {
                var name = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? path : path + ".md";
                if (name.IndexOfAny(['/', '\\', ':', '\0']) < 0 && name is not ("." or ".."))
                {
                    using var folder = await WorkspaceFolders.ResolveAsync(host.StorageProvider, bookmark);
                    using var note = await folder.GetFileAsync(name);
                    if (note is not null)
                    {
                        await OpenScriptNoteAsync(note, heading);
                        return;
                    }
                }
            }
            ShowLinkMessage("This note or project could not be found.");
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            ShowLinkMessage("The linked item could not be opened.");
        }
    }

    private void JumpToHeading(int offset)
    {
        script.CaretOffset = offset;
        script.ScrollToLine(script.Document.GetLineByOffset(offset).LineNumber);
    }

    private async Task OpenScriptNoteAsync(IStorageFile file, string heading)
    {
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream);
        var text = await reader.ReadToEndAsync(lifetime.Token);
        var note = new AvaloniaEdit.TextEditor
        {
            Text = text, IsReadOnly = true, WordWrap = true, FontSize = script.FontSize,
            Padding = new Thickness(12), Height = compact ? 330 : 425, Width = compact ? 315 : 510
        };
        var preview = new MarkdownView(note, compact) { Preview = true, Reading = true };
        preview.Update(text, []);
        preview.LinkInvoked += async destination =>
        {
            if (destination.StartsWith('#') && preview.FindHeading(Uri.UnescapeDataString(destination[1..])) is { } start)
                note.ScrollToLine(note.Document.GetLineByOffset(start).LineNumber);
            else await FollowScriptLinkAsync(destination);
        };
        if (heading.Length > 0 && preview.FindHeading(heading) is { } location)
            note.Loaded += (_, _) => note.ScrollToLine(note.Document.GetLineByOffset(location).LineNumber);
        ShowScriptFlyout(new StackPanel { Spacing = 6, Children = { EditorTheme.Title(file.Name, 14), note } });
    }

    private void ShowLinkMessage(string message)
    {
        var label = EditorTheme.Label(message);
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxWidth = 265;
        ShowScriptFlyout(label);
    }

    private void ShowScriptFlyout(Control body)
    {
        if (scriptModeButton is not { } anchor) return;
        new Flyout { Content = body, Placement = PlacementMode.BottomEdgeAlignedLeft }.ShowAt(anchor);
    }

    private void ChangeScriptZoom(int step)
    {
        if (scriptZoom is not { } zoom) return;
        zoom.Value = step == 0 ? 100 : Math.Clamp((zoom.Value ?? 100) + step, zoom.Minimum, zoom.Maximum);
    }

    private static MenuFlyout Menu(params MenuItem[] items)
    {
        var menu = new MenuFlyout();
        foreach (var item in items) menu.Items.Add(item);
        return menu;
    }

    private static MenuItem ActionItem(string name, Action run)
    {
        var item = new MenuItem { Header = name };
        item.Click += (_, _) => run();
        return item;
    }

    private static Button Tool(string name, EditorIcon icon, Action run)
    {
        var button = WorkspaceToolbar.DockButton(name, EditorIcons.Create(icon));
        button.Click += (_, _) => run();
        return button;
    }

    private void RefreshActions()
    {
        foreach (var tool in scriptTools) tool.IsEnabled = !script.IsReadOnly;
        if (scriptClipButton is not null)
            scriptClipButton.IsEnabled = connection is not null && !switching && script.SelectionLength > 0;
    }

    private void PopulateClipMenu(ItemCollection items)
    {
        items.Clear();
        var source = connection;
        var selected = script.SelectedText;
        var selectionStart = script.SelectionStart;
        var assets = source?.Timeline?.Assets() ?? [];
        foreach (var group in assets.GroupBy(asset => asset.Name, StringComparer.Ordinal))
        {
            var name = group.Key;
            items.Add(ActionItem(name, () =>
            {
                if (source != connection || source is null || binding is null || switching || selected.Length == 0) return;
                if (selectionStart > script.Document.TextLength - selected.Length ||
                    script.Document.GetText(selectionStart, selected.Length) != selected) return;
                var start = binding.ToDocumentIndex(selectionStart);
                var end = binding.ToDocumentIndex(selectionStart + selected.Length);
                if (end <= start) return;
                source.Project.Attach(start, end - start, name);
                RefreshDocument();
                script.Focus();
            }));
        }
        if (items.Count == 0) items.Add(new MenuItem { Header = "Import a clip in Media first", IsEnabled = false });
    }

    private void Wrap(string prefix, string? suffix = null, string empty = "")
    {
        if (script.IsReadOnly) return;
        suffix ??= prefix;
        var start = script.SelectionStart;
        var length = script.SelectionLength;
        var selected = script.SelectedText;
        var doc = script.Document;
        if (length > 0 && start >= prefix.Length && start + length + suffix.Length <= doc.TextLength &&
            doc.GetText(start - prefix.Length, prefix.Length) == prefix &&
            doc.GetText(start + length, suffix.Length) == suffix &&
            !(prefix == "*" && ((start > 1 && doc.GetCharAt(start - 2) == '*') ||
                (start + length + 1 < doc.TextLength && doc.GetCharAt(start + length + 1) == '*'))))
        {
            EditScript(start - prefix.Length, length + prefix.Length + suffix.Length, selected, 0, length);
            return;
        }
        if (length > prefix.Length + suffix.Length && selected.StartsWith(prefix, StringComparison.Ordinal) &&
            selected.EndsWith(suffix, StringComparison.Ordinal) && !(prefix == "*" && selected.StartsWith("**", StringComparison.Ordinal)))
        {
            var inner = selected[prefix.Length..^suffix.Length];
            EditScript(start, length, inner, 0, inner.Length);
            return;
        }
        var body = length == 0 ? empty : selected;
        EditScript(start, length, prefix + body + suffix, prefix.Length, body.Length);
    }

    private void FormatLines(string prefix, bool numbered = false)
    {
        if (script.IsReadOnly) return;
        var doc = script.Document;
        var first = doc.GetLineByOffset(script.SelectionStart);
        var end = script.SelectionStart + Math.Max(0, script.SelectionLength - 1);
        var last = doc.GetLineByOffset(end);
        var original = doc.GetText(first.Offset, last.EndOffset - first.Offset);
        var lines = Regex.Split(original, @"(\r\n|\n|\r)");
        var remove = !numbered && Enumerable.Range(0, (lines.Length + 1) / 2)
            .All(i => lines[i * 2].TrimStart(' ', '\t').StartsWith(prefix, StringComparison.Ordinal));
        var number = 1;
        for (var i = 0; i < lines.Length; i += 2)
        {
            var match = BlockPrefix.Match(lines[i]);
            var indent = match.Groups["indent"].Value;
            var content = lines[i][match.Length..];
            lines[i] = indent + (remove ? "" : numbered ? $"{number++}. " : prefix) + content;
        }
        var replacement = string.Concat(lines);
        var caret = script.SelectionLength == 0;
        EditScript(first.Offset, original.Length, replacement, caret ? replacement.Length : 0, caret ? 0 : replacement.Length);
    }

    private void InsertBlock(string before, string after, string placeholder)
    {
        var line = script.Document.GetLineByOffset(script.SelectionStart);
        if (script.SelectionStart > line.Offset) before = "\n\n" + before;
        if (script.SelectionStart + script.SelectionLength < script.Document.TextLength) after += "\n\n";
        Wrap(before, after, placeholder);
    }

    private void InsertCallout(string kind)
    {
        var content = script.SelectionLength == 0 ? "Callout text" :
            script.SelectedText.ReplaceLineEndings("\n").Replace("\n", "\n> ");
        var prefix = $"> [!{kind}]\n> ";
        var line = script.Document.GetLineByOffset(script.SelectionStart);
        if (script.SelectionStart > line.Offset) prefix = "\n\n" + prefix;
        var suffix = script.SelectionStart + script.SelectionLength < script.Document.TextLength ? "\n\n" : "";
        EditScript(script.SelectionStart, script.SelectionLength, prefix + content + suffix, prefix.Length, content.Length);
    }

    private void InsertTable(bool replacePipe)
    {
        var offset = script.SelectionStart - (replacePipe ? 1 : 0);
        const string table = "| Column 1 | Column 2 |\n| --- | --- |\n|  |  |";
        var line = script.Document.GetLineByOffset(offset);
        var before = offset > line.Offset ? "\n\n" : "";
        var length = replacePipe ? 1 : script.SelectionLength;
        var after = offset + length < script.Document.TextLength ? "\n\n" : "";
        EditScript(offset, length, before + table + after, before.Length + 2, 8);
    }

    private void EditScript(int start, int length, string text, int relativeSelection, int selectionLength)
    {
        if (script.IsReadOnly) return;
        script.Document.Replace(start, length, text);
        script.Focus();
        script.TextArea.Caret.Offset = start + relativeSelection + selectionLength;
        script.Select(start + relativeSelection, selectionLength);
    }

    private void ScriptKeys(object? sender, KeyEventArgs args)
    {
        if (settings.ShortcutMatches(AppCommand.ZoomIn, args)) ChangeScriptZoom(10);
        else if (settings.ShortcutMatches(AppCommand.ZoomOut, args)) ChangeScriptZoom(-10);
        else if (settings.ShortcutMatches(AppCommand.ResetZoom, args)) ChangeScriptZoom(0);
        else if (settings.ShortcutMatches(AppCommand.ToggleReading, args))
            SetScriptMode(scriptMode == ScriptMode.Reading ? "Live Preview" : "Reading");
        else if (settings.ShortcutMatches(AppCommand.Bold, args)) Wrap("**");
        else if (settings.ShortcutMatches(AppCommand.Italic, args)) Wrap("*");
        else if (settings.ShortcutMatches(AppCommand.InsertLink, args)) Wrap("[", "](https://)", "Link text");
        else
        {
            EditBlockAtCaret(args);
            return;
        }
        args.Handled = true;
    }

    private void EditBlockAtCaret(KeyEventArgs args)
    {
        if (script.IsReadOnly) return;
        if ((args.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
        if (args.Key is not (Key.Tab or Key.Enter) || script.SelectionLength != 0) return;
        var doc = script.Document;
        var offset = script.CaretOffset;
        var line = doc.GetLineByOffset(offset);
        var text = doc.GetText(line);
        var backward = args.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (args.Key == Key.Tab && !backward && text.Trim() == "|" && offset == line.EndOffset)
        {
            InsertTable(replacePipe: true);
            args.Handled = true;
            return;
        }
        if (markdown.TableKey(line, offset, args.Key, backward))
        {
            args.Handled = true;
            return;
        }
        var list = ListPrefix.Match(text);
        if (!list.Success) return;
        var indent = list.Groups["indent"].Length;
        var marker = list.Groups["marker"].Value;
        if (args.Key == Key.Tab)
        {
            if (!backward) EditScript(line.Offset, 0, "    ", offset - line.Offset + 4, 0);
            else if (indent > 0)
            {
                var remove = text[0] == '\t' ? 1 : Math.Min(indent, 4);
                doc.Remove(line.Offset, remove);
                script.CaretOffset = Math.Max(line.Offset, offset - remove);
            }
        }
        else if (!backward)
        {
            if (string.IsNullOrWhiteSpace(text[list.Length..]))
                EditScript(line.Offset, line.Length, new string(' ', indent), indent, 0);
            else
            {
                marker = marker.Replace("[x]", "[ ]", StringComparison.OrdinalIgnoreCase);
                var dot = marker.IndexOf('.');
                if (dot > 0 && int.TryParse(marker.AsSpan(0, dot), out var number) && number < int.MaxValue)
                    marker = (number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + marker[dot..];
                var insertion = "\n" + text[..indent] + marker;
                EditScript(offset, 0, insertion, insertion.Length, 0);
            }
        }
        else return;
        args.Handled = true;
    }
}
