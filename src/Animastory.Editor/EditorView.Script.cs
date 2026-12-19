using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;

namespace Animastory;

public sealed partial class EditorView
{
    private enum ScriptMode { Source, LivePreview, Reading }

    private static readonly Regex ListPrefix = new(@"^(?<indent>[ \t]*)(?<marker>(?:[-+*]|\d+\.)[ \t]+(?:\[[ xX]\][ \t]+)?)");
    private static readonly Regex BlockPrefix = new(@"^(?<indent>[ \t]*)(?:(?:#{1,6}|>|[-+*]|\d+\.)[ \t]+(?:\[[ xX]\][ \t]+)?)?");
    private static readonly Regex NumberedPrefix = new(@"^[ \t]*\d+\.[ \t]+");

    private ScriptMode scriptMode = ScriptMode.LivePreview;
    private Control[] scriptTools = [];
    private Button? scriptClipButton;
    private readonly MenuFlyout scriptClipMenu = new();
    private NumericUpDown? scriptZoom;
    private Button? scriptModeButton;
    private Button? scriptMoreButton;
    private Border? scriptExtraTools;
    private string? scriptSourceBaseline;
    private bool scriptDraftActive;
    private bool scriptDraftPersistenceFailed;

    private Control BuildScriptPanel()
    {
        script.Padding = new Thickness(compact ? 14 : 22, 14, compact ? 14 : 22, 18);
        script.FontSize = compact ? 15 : 17;
        var modeButton = WorkspaceToolbar.DockButton("Live Preview", EditorIcons.Create(EditorIcon.Edit));
        scriptModeButton = modeButton;
        var modeMenu = Menu(new[] { "Live Preview", "Source", "Reading" }.Select(mode => ActionItem(mode, () =>
        {
            SetScriptMode(mode);
            if (!compact && scriptMode != ScriptMode.Reading) script.TextArea.Focus();
        })).ToArray());
        var discardDraft = ActionItem("Discard source draft and reload", DiscardScriptDraft);
        modeMenu.Items.Add(discardDraft);
        modeMenu.Opening += (_, _) => discardDraft.IsVisible = scriptDraftActive;
        modeButton.SetValue(InputElement.IsHoldWithMouseEnabledProperty, true);
        modeButton.Click += (_, _) => SetScriptMode(scriptMode switch
        {
            ScriptMode.LivePreview => "Source", ScriptMode.Source => "Reading", _ => "Live Preview"
        });
        modeButton.DoubleTapped += (_, e) => { modeMenu.ShowAt(modeButton); e.Handled = true; };
        modeButton.Holding += (_, e) => { if (e.HoldingState != HoldingState.Started) return; modeMenu.ShowAt(modeButton); e.Handled = true; };
        var bold = Tool("Bold", EditorIcon.Bold, () => Wrap("**"));
        var italic = Tool("Italic", EditorIcon.Italic, () => Wrap("*"));
        var blocks = WorkspaceToolbar.DockButton("Headings and lists", EditorIcons.Create(EditorIcon.Blocks));
        blocks.Flyout = Menu(ActionItem("Heading 1", () => FormatLines("# ")),
            ActionItem("Heading 2", () => FormatLines("## ")), ActionItem("Heading 3", () => FormatLines("### ")),
            ActionItem("Bulleted list", () => FormatLines("- ")), ActionItem("Numbered list", () => FormatLines("1 ", numbered: true)),
            ActionItem("Task list", () => FormatLines("- [ ] ")), ActionItem("Quote", () => FormatLines("> ")));
        var table = Tool("Insert table", EditorIcon.Table,
            () => InsertTable(replacePipe: false));
        var highlight = Tool("Highlight", EditorIcon.Highlight, () => Wrap("=="));
        var strike = Tool("Strikethrough", EditorIcon.Strikethrough, () => Wrap("~~"));
        var code = Tool("Inline code", EditorIcon.Code, () => Wrap("`"));
        var codeBlock = Tool("Code block", EditorIcon.CodeBlock, () => InsertBlock("```\n", "\n```", "Code"));
        scriptClipButton = WorkspaceToolbar.DockButton("Link clip to script", EditorIcons.Create(EditorIcon.Link));
        scriptClipButton.MinHeight = scriptClipButton.MinWidth = compact ? 44 : 38;
        scriptClipButton.Click += (_, _) => ShowScriptClipMenu();
        var narrate = Tool("Narrate selected text", EditorIcon.Narrate, () => _ = NarrateSelectionAsync());
        narrate.IsVisible = OperatingSystem.IsWindows() && !compact;
        narrationButton = narrate;
        var callouts = WorkspaceToolbar.DockButton("Insert callout", EditorIcons.Create(EditorIcon.Callout));
        callouts.Flyout = Menu(new[] { "Note", "Tip", "Attention", "Success", "Summary", "Question", "Example", "Important", "Warning", "Danger", "Quote" }
            .Select(kind => ActionItem(kind, () => InsertCallout(kind.ToLowerInvariant()))).ToArray());
        scriptTools = [bold, italic, highlight, blocks, strike, code, codeBlock, table, callouts];
        var outline = BuildScriptOutline();
        var speech = BuildSpeechButton();
        var zoomControls = BuildScriptZoom();
        var edge = BuildScriptToolbar(modeButton, outline, bold, italic, narrate, speech, scriptClipButton, zoomControls);
        var findRow = BuildScriptSearchRow();
        var scriptBody = BuildLinkedScriptBody();
        var linkArea = linkStrip;
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), Children = { edge, findRow, linkArea, scriptBody } };
        Grid.SetRow(findRow, 1);
        Grid.SetRow(linkArea, 2);
        Grid.SetRow(scriptBody, 3);
        body.AddHandler(KeyDownEvent, ScriptPanelKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        script.TextArea.AddHandler(KeyDownEvent, ScriptKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return body;
    }

    private Control BuildScriptToolbar(Button mode, Button outline, Button bold, Button italic,
        Button narrate, Button speech, Button link, Control zoom)
    {
        var slot = compact ? 44 : 38;
        var more = WorkspaceToolbar.DockButton("More script tools", EditorIcons.Create(EditorIcon.More));
        scriptMoreButton = more;
        foreach (var tool in scriptTools.OfType<Button>().Concat([mode, outline, scriptSearch, narrate, speech, link, more, expandScript]))
        {
            tool.MinWidth = tool.MinHeight = slot;
            tool.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        zoom.MinWidth = slot;
        zoom.HorizontalAlignment = HorizontalAlignment.Stretch;

        var primary = new UniformGrid { HorizontalAlignment = HorizontalAlignment.Left };
        var additional = new UniformGrid();
        scriptExtraTools = new Border
        {
            Name = "ScriptExtraTools", Background = EditorTheme.Panel, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(2, 2),
            IsVisible = false, Child = additional
        };
        var narrowHost = new StackPanel { Children = { primary, scriptExtraTools } };
        more.Click += (_, _) =>
        {
            if (CloseScriptExtraTools()) return;
            if (CloseScriptSearch()) more.Focus();
            SetScriptExtraToolsExpanded(true);
        };

        var separator = new Border { Width = 1, Height = 24, Margin = new Thickness(2, 0),
            VerticalAlignment = VerticalAlignment.Center, Background = EditorTheme.Frame };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var edge = new Border
        {
            Padding = new Thickness(1, 1),
            BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var scrollTools = new ScrollViewer
        {
            Content = bar, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var wideRow = new DockPanel();
        var wideHost = new StackPanel { Children = { wideRow, BuildScriptToolsScrollBar(scrollTools) } };
        wideHost.AddHandler(PointerWheelChangedEvent, (_, args) =>
        {
            var delta = args.Delta.X != 0 ? args.Delta.X : args.Delta.Y;
            if (delta != 0 && scrollTools.Extent.Width > scrollTools.Viewport.Width)
            {
                var next = Math.Clamp(scrollTools.Offset.X - delta * 52, 0,
                    scrollTools.Extent.Width - scrollTools.Viewport.Width);
                scrollTools.Offset = new Vector(next, 0);
                args.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        edge.Child = new StackPanel { Children = { narrowHost, wideHost } };
        (bool Narrow, bool Link, bool Mode)? rendered = null;
        edge.SizeChanged += (_, _) => ArrangeToolbar(edge.Bounds.Width);
        ArrangeToolbar(compact ? 280 : 620);
        return edge;

        void ArrangeToolbar(double width)
        {
            if (width <= 0) return;
            var narrow = compact || width < 480;
            var available = width - edge.Padding.Left - edge.Padding.Right;
            var directLink = narrow && available >= 7 * slot;
            var directMode = narrow && available >= 8 * slot;
            var layout = (narrow, directLink, directMode);
            if (rendered == layout)
            {
                if (narrow) PackNarrowTools(available);
                return;
            }
            rendered = layout;

            primary.Children.Clear();
            additional.Children.Clear();
            bar.Children.Clear();
            wideRow.Children.Clear();
            narrowHost.IsVisible = narrow;
            wideHost.IsVisible = !narrow;
            if (narrow)
            {
                if (directMode) primary.Children.Add(mode);
                primary.Children.AddRange([outline, scriptSearch, bold, italic]);
                if (directLink) primary.Children.Add(link);
                primary.Children.AddRange([more, expandScript]);

                if (!directLink) additional.Children.Add(link);
                if (!directMode) additional.Children.Add(mode);
                if (narrate.IsVisible) additional.Children.Add(narrate);
                additional.Children.AddRange([speech, zoom]);
                additional.Children.AddRange(scriptTools.Skip(2));
                PackNarrowTools(available);
            }
            else
            {
                CloseScriptExtraTools();
                wideRow.Children.AddRange([mode, outline, scriptSearch, bold, italic]);
                foreach (var tool in new[] { (Control)expandScript, zoom, link })
                {
                    DockPanel.SetDock(tool, Dock.Right);
                    wideRow.Children.Add(tool);
                }
                bar.Children.AddRange([narrate, speech, separator]);
                bar.Children.AddRange(scriptTools.Skip(2));
                wideRow.Children.Add(scrollTools);
            }
        }

        void PackNarrowTools(double width)
        {
            primary.Columns = BalancedColumns(primary.Children.Count, width);
            primary.HorizontalAlignment = primary.Columns == primary.Children.Count
                ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            additional.Columns = BalancedColumns(additional.Children.Count,
                width - scriptExtraTools.Padding.Left - scriptExtraTools.Padding.Right);
        }

        int BalancedColumns(int count, double width)
        {
            // Use the fewest rows that fit, then share the tools between those rows.
            // A single trailing icon should not consume an entire toolbar row.
            var capacity = Math.Max(1, (int)(width / slot));
            var rows = (int)Math.Ceiling((double)count / capacity);
            return (int)Math.Ceiling((double)count / rows);
        }
    }

    private void SetScriptExtraToolsExpanded(bool expanded)
    {
        if (scriptExtraTools is not { } panel || scriptMoreButton is not { } button) return;
        panel.IsVisible = expanded;
        button.Content = EditorIcons.Create(expanded ? EditorIcon.Up : EditorIcon.More);
        WorkspaceToolbar.SetActive(button, expanded);
        ToolTip.SetTip(button, EditorStrings.Get(expanded ? "Hide script tools" : "More script tools"));
    }

    private bool CloseScriptExtraTools()
    {
        if (scriptExtraTools?.IsVisible != true) return false;
        SetScriptExtraToolsExpanded(false);
        return true;
    }

    private static ScrollBar BuildScriptToolsScrollBar(ScrollViewer tools)
    {
        var scrollbar = new ScrollBar
        {
            Name = "ScriptToolsScrollBar",
            Orientation = Orientation.Horizontal, AllowAutoHide = false,
            IsVisible = false, Height = 14, Margin = new Thickness(3, 0, 3, 1),
            Template = (IControlTemplate)Application.Current!.FindResource("ScriptToolsScrollTemplate")!,
            SmallChange = 44
        };
        var updating = false;
        tools.ScrollChanged += (_, _) =>
        {
            updating = true;
            try
            {
                scrollbar.Maximum = Math.Max(0, tools.Extent.Width - tools.Viewport.Width);
                scrollbar.ViewportSize = scrollbar.LargeChange = tools.Viewport.Width;
                scrollbar.Value = tools.Offset.X;
                scrollbar.IsVisible = scrollbar.Maximum > 0;
            }
            finally { updating = false; }
        };
        scrollbar.ValueChanged += (_, _) =>
        {
            if (!updating) tools.Offset = new Vector(scrollbar.Value, 0);
        };
        scrollbar.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (args.Pointer.Type == PointerType.Mouse && !args.GetCurrentPoint(scrollbar).Properties.IsLeftButtonPressed) return;
            if (args.Source is Visual source && source.FindAncestorOfType<Thumb>(includeSelf: true) is not null) return;
            if (scrollbar.GetVisualDescendants().OfType<Thumb>().FirstOrDefault() is not { } thumb) return;
            var travel = scrollbar.Bounds.Width - thumb.Bounds.Width;
            if (travel <= 0) return;
            var position = args.GetPosition(scrollbar).X - thumb.Bounds.Width / 2;
            scrollbar.Value = Math.Clamp(position / travel, 0, 1) * scrollbar.Maximum;
            args.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return scrollbar;
    }

    private Control BuildScriptZoom()
    {
        var down = Tool("Smaller script text", EditorIcon.Minus, () => ChangeScriptZoom(-10));
        var up = Tool("Larger script text", EditorIcon.Add, () => ChangeScriptZoom(10));
        down.MinWidth = up.MinWidth = compact ? 44 : 38;
        down.MinHeight = up.MinHeight = compact ? 44 : 38;
        scriptZoom = new EditorNumberBox
        {
            Value = 100, Minimum = 60, Maximum = 180, Increment = 10, FormatString = "0", ShowButtonSpinner = false,
            MinWidth = 0, MinHeight = 0, Width = 59, Height = 38, FontSize = 14, Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(scriptZoom, "Script zoom percent");
        EditorStrings.Bind(scriptZoom, ToolTip.TipProperty, "Script zoom %");
        var zoomButton = EditorStrings.IconButton("Script text size", quiet: true);
        AutomationProperties.SetName(zoomButton, "Script text size");
        var scriptZoomCaption = EditorTheme.Label("100%", 12);
        zoomButton.Content = scriptZoomCaption;
        zoomButton.MinHeight = compact ? 44 : 38;
        zoomButton.Padding = new Thickness(3);
        scriptZoom.ValueChanged += (_, args) =>
        {
            if (args.NewValue is decimal value)
            {
                script.FontSize = (compact ? 15 : 17) * (double)value / 100;
                scriptZoomCaption.Text = $"{value:0}%";
            }
        };
        var unit = EditorTheme.Label("%", 11);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { down, scriptZoom, unit, up }
        };
        var reset = EditorStrings.Button("Reset to 100%", quiet: true);
        reset.Click += (_, _) => ChangeScriptZoom(0);
        zoomButton.Flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = new StackPanel { Spacing = 8, Children = { EditorStrings.Title("Text size", 14), controls, reset } }
        };
        return zoomButton;
    }

    private void SetScriptMode(string mode)
    {
        if (scriptMode == ScriptMode.Source && (scriptDraftActive || !ScriptLinksMarkdown.Read(script.Text ?? "").Valid))
        {
            NotifyAction(EditorStrings.Get("Complete or remove script link markers before changing view"), error: true);
            return;
        }
        var wasSource = scriptMode == ScriptMode.Source;
        var plainCaret = ToPlainOffset(script.Text ?? "", script.CaretOffset);
        scriptMode = mode switch { "Source" => ScriptMode.Source, "Reading" => ScriptMode.Reading, _ => ScriptMode.LivePreview };
        if (scriptModeButton is not { } button) return;
        button.Content = EditorIcons.Create(scriptMode switch
        {
            ScriptMode.Source => EditorIcon.Source,
            ScriptMode.Reading => EditorIcon.Reading,
            _ => EditorIcon.Edit
        });
        AutomationProperties.SetName(button, mode);
        ToolTip.SetTip(button, EditorStrings.Get(mode));
        if (wasSource != (scriptMode == ScriptMode.Source)) RefreshScriptProjection(plainCaret);
        RefreshPreview();
    }

    private string? ScriptDraftPath => currentId is { } id ? Path.Combine(WorkspaceRoot, id, "script-source-draft.md") : null;
    private string? ScriptDraftBasePath => currentId is { } id ? Path.Combine(WorkspaceRoot, id, "script-source-draft-base.json") : null;

    private string? SourceBaseline() => connection is { } source
        ? System.Text.Json.JsonSerializer.Serialize(new { source.Project.Script, Links = source.Project.Clips() }) : null;

    private void SaveScriptDraft(string value)
    {
        var firstSave = !scriptDraftActive;
        scriptDraftActive = true;
        RefreshActions();
        try
        {
            if (firstSave)
            {
                if (ScriptDraftBasePath is not { } baseline || scriptSourceBaseline is not { } snapshot)
                    throw new IOException("Script draft baseline is unavailable.");
                File.WriteAllText(baseline, snapshot);
            }
            if (ScriptDraftPath is not { } path) throw new IOException("Script draft path is unavailable.");
            File.WriteAllText(path, value);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            scriptDraftPersistenceFailed = true;
            NotifyAction(EditorStrings.Get("Could not save script source draft"), error: true);
        }
    }

    private void DeleteScriptDraft()
    {
        scriptDraftActive = false;
        scriptDraftPersistenceFailed = false;
        try
        {
            if (ScriptDraftPath is { } path && File.Exists(path)) File.Delete(path);
            if (ScriptDraftBasePath is { } baseline && File.Exists(baseline)) File.Delete(baseline);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void DiscardScriptDraft()
    {
        if (!scriptDraftActive || binding is null) return;
        DeleteScriptDraft();
        var previous = rendering;
        rendering = true;
        try { script.Text = ScriptLinksMarkdown.Write(binding.Value, clips); }
        finally { rendering = previous; }
        RefreshDocument();
        RefreshScriptProjection();
        scriptSourceBaseline = SourceBaseline();
        RefreshPreview();
    }

    private void RestoreScriptDraft()
    {
        try
        {
            if (ScriptDraftPath is not { } path || !File.Exists(path)) return;
            var draft = File.ReadAllText(path);
            SetScriptMode("Source");
            scriptSourceBaseline = ScriptDraftBasePath is { } baseline && File.Exists(baseline) ? File.ReadAllText(baseline) : null;
            scriptDraftActive = true;
            scriptDraftPersistenceFailed = scriptSourceBaseline is null;
            rendering = true;
            try { script.Text = draft; }
            finally { rendering = false; }
            RefreshActions();
            NotifyAction(EditorStrings.Get("Recovered unfinished script source draft"), error: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { NotifyAction(EditorStrings.Get("Could not recover script source draft"), error: true); }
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

    private static MenuItem ActionItem(string name, Action run, bool localize = true)
    {
        var item = localize ? EditorStrings.Menu(name) : new MenuItem { Header = name };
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
        toolbar.UpdateHistory(CanUndoEdit, CanRedoEdit);
        scriptOutline.IsEnabled = binding is not null && !switching;
        scriptSearch.IsEnabled = scriptOutline.IsEnabled;
        if (narrationButton is { } narration) narration.IsEnabled = !narrationInProgress && !scriptDraftActive &&
            (scriptMode != ScriptMode.Source || ScriptLinksMarkdown.Read(script.Text ?? "").Valid);
        foreach (var tool in scriptTools) tool.IsEnabled = !script.IsReadOnly;
        if (scriptClipButton is not null)
            scriptClipButton.IsEnabled = connection is not null && !switching && !scriptDraftActive &&
                (script.SelectionLength > 0 || script.Document.GetLineByOffset(script.CaretOffset).Length > 0);
    }

    private void ShowScriptClipMenu()
    {
        if (scriptClipButton is not { IsEnabled: true } button) return;
        if (scriptClipMenu.IsOpen) { scriptClipMenu.Hide(); return; }
        PopulateClipMenu(scriptClipMenu.Items);
        if (scriptClipMenu.Items.Count != 0) scriptClipMenu.ShowAt(button);
    }

    private void PopulateClipMenu(ItemCollection items)
    {
        items.Clear();
        var source = connection;
        var visible = script.Text ?? "";
        var projection = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.Read(visible) : null;
        if (source is null || binding is null || projection is { Valid: false }) return;
        var plain = projection?.Text ?? visible;
        var range = script.SelectionLength > 0
            ? (ToPlainOffset(visible, script.SelectionStart), ToPlainOffset(visible, script.SelectionStart + script.SelectionLength))
            : markdown.LinkBlock(plain, ToPlainOffset(visible, script.CaretOffset));
        if (range is not (int first, int last) || last <= first) return;
        var snapshot = source.Timeline?.Snapshot();
        if (snapshot is null || snapshot.Clips.Count == 0)
        {
            var hint = EditorStrings.Menu("Add a clip to the timeline first");
            hint.IsEnabled = false;
            items.Add(hint);
            return;
        }
        var startIndex = binding.ToDocumentIndex(first);
        var endIndex = binding.ToDocumentIndex(last);
        var linked = clips.Where(link => link.Start == startIndex && link.Length == endIndex - startIndex)
            .Select(link => link.TimelineClipId).ToHashSet();
        foreach (var group in snapshot.Clips.OrderBy(c => c.StartMs).GroupBy(snapshot.TrackFor))
        {
            var track = snapshot.Tracks.First(t => t.Id == group.Key);
            var label = $"{EditorStrings.Get(track.Kind.ToString())} {track.Order + 1}";
            var destination = items;
            if (snapshot.Clips.Count > 10)
            {
                var submenu = new MenuItem { Header = label };
                items.Add(submenu);
                destination = submenu.Items;
            }
            foreach (var clip in group)
            {
                var name = $"{TimelineSurface.FormatTime(clip.StartMs)}  ·  {clip.Asset.Name}";
                var entry = ActionItem(name, () =>
                {
                    if (source != connection || binding is null || switching || visible != script.Text ||
                        source.Timeline?.Snapshot().FindClip(clip.Id) is null) return;
                    var start = binding.ToDocumentIndex(first);
                    var end = binding.ToDocumentIndex(last);
                    if (end <= start || clips.Any(link => link.TimelineClipId == clip.Id &&
                        link.Start == start && link.Length == end - start)) return;
                    source.Project.AttachClip(start, end - start, clip.Id, clip.Asset.Name);
                    RefreshDocument();
                    if (!compact) script.TextArea.Focus();
                }, localize: false);
                entry.IsEnabled = !linked.Contains(clip.Id);
                destination.Add(entry);
            }
        }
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
        var remove = Enumerable.Range(0, (lines.Length + 1) / 2)
            .All(i => numbered ? NumberedPrefix.IsMatch(lines[i * 2])
                : lines[i * 2].TrimStart(' ', '\t').StartsWith(prefix, StringComparison.Ordinal));
        var caret = script.SelectionLength == 0;
        var relativeCaret = script.CaretOffset - first.Offset;
        var number = 1;
        for (var i = 0; i < lines.Length; i += 2)
        {
            var match = BlockPrefix.Match(lines[i]);
            var indent = match.Groups["indent"].Value;
            var content = lines[i][match.Length..];
            var newPrefix = remove ? "" : numbered ? $"{number++}. " : prefix;
            lines[i] = indent + newPrefix + content;
            if (caret && i == 0 && relativeCaret >= indent.Length)
                relativeCaret = indent.Length + newPrefix.Length + Math.Max(0, relativeCaret - match.Length);
        }
        var replacement = string.Concat(lines);
        EditScript(first.Offset, original.Length, replacement, caret ? relativeCaret : 0, caret ? 0 : replacement.Length);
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
        script.TextArea.Focus();
        script.TextArea.Caret.Offset = start + relativeSelection + selectionLength;
        script.Select(start + relativeSelection, selectionLength);
    }

    private void ScriptKeys(object? sender, KeyEventArgs args)
    {
        var gesture = AppSettings.Gesture(args);
        if (TryRunScriptShortcut(gesture) || EditorShortcuts.Definitions
            .Where(item => item.Key <= AppCommand.Paste)
            .Any(item => item.Value.Default == gesture || item.Value.Alias == gesture))
        {
            args.Handled = true;
            return;
        }
        EditBlockAtCaret(args);
    }

    private bool TryRunScriptShortcut(string gesture)
    {
        if (!HasOpenProject || section != WorkspaceSection.Script) return false;
        foreach (var command in EditorShortcuts.Definitions.Keys)
        {
            if (command > AppCommand.Source || !settings.ShortcutMatches(command, gesture)) continue;
            if (script.IsReadOnly && command <= AppCommand.LinkClip && command is not (AppCommand.SelectAll or AppCommand.Copy))
                return false;
            switch (command)
            {
                case AppCommand.Undo: DesktopUndo(); break;
                case AppCommand.Redo: DesktopRedo(); break;
                case AppCommand.SelectAll: script.SelectAll(); break;
                case AppCommand.Cut: script.Cut(); break;
                case AppCommand.Copy: script.Copy(); break;
                case AppCommand.Paste: script.Paste(); break;
                case AppCommand.Bold: Wrap("**"); break;
                case AppCommand.Italic: Wrap("*"); break;
                case AppCommand.Highlight: Wrap("=="); break;
                case AppCommand.Strikethrough: Wrap("~~"); break;
                case AppCommand.InlineCode: Wrap("`"); break;
                case AppCommand.CodeBlock: InsertBlock("```\n", "\n```", "Code"); break;
                case AppCommand.Heading1: FormatLines("# "); break;
                case AppCommand.Heading2: FormatLines("## "); break;
                case AppCommand.Heading3: FormatLines("### "); break;
                case AppCommand.BulletList: FormatLines("- "); break;
                case AppCommand.NumberedList: FormatLines("1 ", numbered: true); break;
                case AppCommand.TaskList: FormatLines("- [ ] "); break;
                case AppCommand.Quote: FormatLines("> "); break;
                case AppCommand.Table: InsertTable(replacePipe: false); break;
                case AppCommand.Callout: InsertCallout("note"); break;
                case AppCommand.LinkClip:
                    if (scriptClipButton is not { IsEnabled: true }) return false;
                    ShowScriptClipMenu();
                    break;
                case AppCommand.ZoomIn: ChangeScriptZoom(10); break;
                case AppCommand.ZoomOut: ChangeScriptZoom(-10); break;
                case AppCommand.ResetZoom: ChangeScriptZoom(0); break;
                case AppCommand.ToggleReading: SetScriptMode(scriptMode == ScriptMode.Reading ? "Live Preview" : "Reading"); break;
                case AppCommand.LivePreview: SetScriptMode("Live Preview"); break;
                case AppCommand.Source: SetScriptMode("Source"); break;
            }
            return true;
        }
        return false;
    }

    private void EditBlockAtCaret(KeyEventArgs args)
    {
        if (script.IsReadOnly) return;
        if ((args.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
        if (args.Key is not (Key.Tab or Key.Enter) || script.SelectionLength != 0) return;
        var doc = script.Document;
        var offset = script.CaretOffset;
        var line = doc.GetLineByOffset(offset);
        if (markdown.IsCodeLine(line)) return;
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
        if (!list.Success || offset - line.Offset < list.Length) return;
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
