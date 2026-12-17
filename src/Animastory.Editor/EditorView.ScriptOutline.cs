using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly Button scriptOutline = WorkspaceToolbar.DockButton("Script outline", EditorIcons.Create(EditorIcon.Outline));

    private Button BuildScriptOutline()
    {
        var list = new ListBox { Background = Brushes.Transparent };
        EditorStrings.Bind(list, AutomationProperties.NameProperty, "Script outline");
        list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>()) { Setters =
        {
            new Setter(PaddingProperty, new Thickness(8, 2))
        } });
        list.ItemTemplate = new FuncDataTemplate<MarkdownView.Heading>((heading, _) =>
        {
            if (heading is null) return null;
            var label = new TextBlock { Text = heading.Text, FontSize = compact ? 14 : 13,
                FontWeight = heading.Level == 1 ? FontWeight.SemiBold : FontWeight.Normal,
                Margin = new Thickness((heading.Level - 1) * 10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(label, heading.Text);
            return new Border { MinHeight = compact ? 39 : 27, Child = label };
        });
        var empty = EditorStrings.Label("No headings yet");
        empty.Margin = new Thickness(0, 4, 0, 6);
        var content = new StackPanel { Spacing = 6, Children = { EditorStrings.Title("Script outline", 14), list, empty } };
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = content };
        scriptOutline.Flyout = flyout;
        flyout.Opening += (_, _) =>
        {
            var text = script.Text ?? "";
            var caret = ToPlainOffset(text, script.CaretOffset);
            var headings = markdown.ReadHeadings(PlainScriptText());
            content.Width = Math.Clamp(script.Bounds.Width - 28, 150, compact ? 300 : 340);
            list.MaxHeight = Math.Clamp(script.Bounds.Height - 60, 88, compact ? 430 : 350);
            list.ItemsSource = headings;
            list.SelectedItem = headings.LastOrDefault(head => head.Offset <= caret);
            list.IsVisible = headings.Length != 0;
            empty.IsVisible = !list.IsVisible;
        };
        flyout.Opened += (_, _) =>
        {
            if (!compact && list.IsVisible) list.Focus();
            if (list.SelectedItem is { } current) list.ScrollIntoView(current);
        };
        script.TextChanged += (_, _) => { if (flyout.IsOpen) flyout.Hide(); };
        list.Tapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is MarkdownView.Heading heading)
                JumpToHeading(heading);
        };
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || list.SelectedItem is not MarkdownView.Heading heading) return;
            e.Handled = true;
            JumpToHeading(heading);
        }, RoutingStrategies.Tunnel);
        return scriptOutline;

        void JumpToHeading(MarkdownView.Heading heading)
        {
            flyout.Hide();
            var text = script.Text ?? "";
            var offset = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.SourceOffset(ScriptLinksMarkdown.Read(text), heading.Offset)
                : heading.Offset;
            script.Select(offset, 0);
            script.CaretOffset = offset;
            manualReadingUntil = Environment.TickCount64 + TimelineEditor.ManualScrollDelay;
            var project = connection;
            Dispatcher.UIThread.Post(() =>
            {
                if (connection != project || script.CaretOffset != offset || section != WorkspaceSection.Script) return;
                if (!compact) script.TextArea.Focus();
                var location = script.Document.GetLocation(offset);
                script.ScrollTo(location.Line, location.Column);
                ShowCaretLinks();
            }, DispatcherPriority.Loaded);
        }
    }
}
