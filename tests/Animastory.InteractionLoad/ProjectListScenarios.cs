using Avalonia;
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
        var editor = new EditorView(new FakeBackend(), AppSettings.Load(Path.Combine(Harness.Directory, "discovery-settings.json")), compact: true);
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
            search.Text = "qa-alpha ALPHA";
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
            panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(button => Equals(button.Content, "Apply filters"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Harness.Pump();
            Harness.Check(!Cards().Any(name => name is "Open Alpha" or "Open Zulu") && Cards().Contains("Open Untimed"),
                "Opening-date filters exclude dated projects and preserve legacy ones.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void ProjectListCombinationAndRestart()
    {
        var root = Path.Combine(AppData.Root, "workspaces");
        var settingsFile = Path.Combine(Harness.Directory, "projects-settings.json");
        var projects = new[] { "catalog-zulu", "catalog-alpha", "catalog-third" };
        foreach (var id in projects)
        {
            var path = Path.Combine(root, id);
            ProjectMetadataStore.Write(path, new(id));
            if (id != "catalog-third") WorkspaceFolders.Remember(path, new("fixture", null, "QA folder"));
        }

        RunView(compact: false, 1, (editor, view) =>
        {
            foreach (var id in projects)
            {
                Harness.Wait(editor.OpenFromProjectsAsync(id));
                Harness.RunFor(25);
            }
            Harness.Wait(editor.DesktopShowProjectsAsync());
            CheckCards(view, "catalog-third", "catalog-alpha", "catalog-zulu");
            Search(view).Text = "CATALOG FOLDER";
            Harness.Pump();
            CheckCards(view, "catalog-alpha", "catalog-zulu");
            SetDateFilter(view, location: 2, date: 1);
            ChooseSort(view, "Project name, Z to A");
            CheckCards(view, "catalog-zulu", "catalog-alpha");
            ButtonNamed(view, "Refresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckCards(view, "catalog-zulu", "catalog-alpha");
            Search(view).Text = "missing project";
            Harness.Pump();
            CheckCards(view);
            var reset = view.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Reset search and filters"));
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Harness.Pump();
            CheckCards(view, "catalog-zulu", "catalog-third", "catalog-alpha");
        });

        RunView(compact: true, 2, (_, view) =>
        {
            Harness.Check(AppSettings.Load(settingsFile).ProjectSort == ProjectSort.NameDescending,
                "The explicitly chosen sort should survive rebuilding the editor.");
            CheckCards(view, "catalog-zulu", "catalog-third", "catalog-alpha");
            ChooseSort(view, "Last opened, newest first");
            CheckCards(view, "catalog-third", "catalog-alpha", "catalog-zulu");
        });
        RunView(compact: false, 3, (_, view) => CheckCards(view, "catalog-third", "catalog-alpha", "catalog-zulu"));

        void RunView(bool compact, int pass, Action<EditorView, ProjectsView> check)
        {
            var editor = new EditorView(new FakeBackend(), AppSettings.Load(settingsFile), compact);
            var window = Harness.Show(editor, compact ? 320 : 535, 760);
            try
            {
                Harness.Wait(editor.DesktopShowProjectsAsync());
                var view = editor.GetVisualDescendants().OfType<ProjectsView>().Single();
                check(editor, view);
                EditorStrings.SetLanguage("ru");
                window.UpdateLayout();
                Harness.RunFor(50);
                var search = Search(view);
                var row = (Grid)search.Parent!;
                Harness.Check(search.PlaceholderText == "Поиск проектов" && search.Bounds.Width >= 115,
                    $"The Russian search label should fit in the compact row on pass {pass}.");
                var buttons = row.Children.OfType<Button>().ToArray();
                Harness.Check(buttons.Length == 3 && buttons.All(button => button.Bounds is { Width: >= 44, Height: >= 44 } &&
                    button.Bounds.Right <= row.Bounds.Width + .5),
                    $"All list actions must remain visible and tappable on pass {pass}.");
                var create = ButtonNamed(view, EditorStrings.Get("Create project"));
                var open = ButtonNamed(view, EditorStrings.Get("Open project"));
                Harness.Check(create.Parent == open.Parent && create.Bounds.Height <= 52 &&
                    Math.Abs(create.Bounds.Center.Y - open.Bounds.Center.Y) < .5,
                    "Create and Open must share one row in Russian.");
            }
            finally
            {
                EditorStrings.SetLanguage("en");
                Harness.Wait(editor.CloseProjectAsync());
                window.Close();
            }
        }

        static TextBox Search(ProjectsView view) => view.GetVisualDescendants().OfType<TextBox>()
            .Single(box => AutomationProperties.GetName(box) == "Search projects");
        static Button ButtonNamed(ProjectsView view, string name) => view.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == name);
        static void ChooseSort(ProjectsView view, string label)
        {
            var menu = (MenuFlyout)ButtonNamed(view, "Sort").Flyout!;
            menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, label)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Harness.Pump();
        }
        static void SetDateFilter(ProjectsView view, int location, int date)
        {
            var popup = (Flyout)ButtonNamed(view, "Filters").Flyout!;
            var content = (StackPanel)popup.Content!;
            var fields = content.Children.OfType<ComboBox>().ToArray();
            fields[0].SelectedIndex = location;
            fields[1].SelectedIndex = date;
            content.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                .Single(button => Equals(button.Content, "Apply filters")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Harness.Pump();
        }
        static void CheckCards(ProjectsView view, params string[] expected)
        {
            const string prefix = "Open catalog-";
            var names = view.GetVisualDescendants().OfType<Button>()
                .Select(AutomationProperties.GetName).Where(name => name?.StartsWith(prefix, StringComparison.Ordinal) == true)
                .Select(name => name![5..]).ToArray();
            Harness.Check(names.SequenceEqual(expected), $"Expected {string.Join(", ", expected)}. Found {string.Join(", ", names)}.");
        }
    }
}
