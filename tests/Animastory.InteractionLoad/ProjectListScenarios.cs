using Animastory;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void ProjectListDiscovery()
    {
        var root = Path.Combine(AppData.Root, "workspaces");
        var first = Path.Combine(root, "qa-alpha");
        var second = Path.Combine(root, "qa-zulu");
        var empty = Path.Combine(root, "qa-legacy");
        SeedWorkspace("qa-alpha", "Alpha marker", 2000);
        SeedWorkspace("qa-zulu", "Zulu marker", 2000);
        ProjectMetadataStore.Write(first, new("Alpha"));
        ProjectMetadataStore.Write(second, new("Zulu"));
        ProjectMetadataStore.Write(empty, new("Untimed"));
        var editor = new EditorView(new FakeBackend(), compact: true);
        var window = Harness.Show(editor, 385, 860);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync("qa-alpha"));
            Harness.RunFor(80);
            Harness.Wait(editor.OpenFromProjectsAsync("qa-zulu"));
            Harness.Check(ProjectMetadataStore.ReadLastOpened(second) > ProjectMetadataStore.ReadLastOpened(first) &&
                ProjectMetadataStore.ReadLastOpened(empty) is null, "Record successful opens and leave old projects undated.");
            Harness.Wait(editor.DesktopShowProjectsAsync());
            var view = editor.GetVisualDescendants().OfType<ProjectsView>().Single();
            var list = view.GetVisualDescendants().OfType<WrapPanel>()
                .Single(panel => panel.Children.OfType<Border>().Any());
            IEnumerable<string?> Cards() => list.Children
                .Select(card => card.GetVisualDescendants().OfType<Button>().Select(AutomationProperties.GetName)
                    .FirstOrDefault(name => name?.StartsWith("Open ", StringComparison.Ordinal) == true));
            Harness.Check(Cards().Take(2).SequenceEqual(new[] { "Open Zulu", "Open Alpha" }),
                "Most recently opened project should be first.");
            Harness.Check(list.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.StartsWith("Opened ", StringComparison.Ordinal) == true),
                "Cards should show the last opening date.");
            var search = view.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "Search projects");
            search.Text = "qa ALPHA";
            Harness.RunFor(80);
            Harness.Check(Cards().SequenceEqual(new[] { "Open Alpha" }), "Search by name and ID, case-insensitively.");
            search.Text = "";
            Harness.RunFor(80);
            var sort = view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Sort");
            var menu = (MenuFlyout)sort.Flyout!;
            menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Project name, A to Z"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Harness.Pump();
            Harness.Check(Cards().Where(name => name is "Open Alpha" or "Open Zulu").SequenceEqual(new[] { "Open Alpha", "Open Zulu" }),
                "Project name sorting should override recent opening order.");
            var filter = view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Filters");
            var refresh = view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Refresh");
            Harness.Check(search.Parent == filter.Parent && filter.Parent == sort.Parent && sort.Parent == refresh.Parent &&
                new[] { filter, sort, refresh }.All(button => button.Content is PathIcon && button.Bounds.Width >= 44),
                "The three icon buttons and search must share a row with comfortable touch targets.");
            var popup = (Flyout)filter.Flyout!;
            var panel = (StackPanel)popup.Content!;
            panel.Children.OfType<ComboBox>().Last().SelectedIndex = 3;
            panel.Children.OfType<Button>().Single(button => Equals(button.Content, "Apply filters"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Harness.Pump();
            Harness.Check(!Cards().Any(name => name is "Open Alpha" or "Open Zulu") && Cards().Contains("Open Untimed"),
                "Opening-date filters exclude dated projects and preserve legacy ones.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }
}
