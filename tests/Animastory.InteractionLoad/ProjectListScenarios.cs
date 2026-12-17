using Avalonia;
using Animastory;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void ResumeProjectWorkspace()
    {
        foreach (var compact in new[] { false, true })
        {
            var id = compact ? "resume-pocket" : "resume-desktop";
            var settings = AppSettings.Load(Path.Combine(Harness.Directory, id + "-settings.json"));
            const int caret = 193;
            const long time = 27000;
            var opening = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
            Harness.Wait(opening);
            var fixture = opening.Result;
            fixture.Project.Append(string.Join("\n\n", Enumerable.Repeat("The camera crosses the station.", 30)));
            Harness.Wait(fixture.Timeline!.EditAsync(document =>
                document.Append(new MediaAsset("resume.png", "resume.png", MediaKind.Video, 34000, false, IsStill: true))).AsTask());
            Harness.Wait(fixture.DisposeAsync().AsTask());

            CheckSession(editor =>
            {
                var seek = editor.RunAutomationAsync(new EditorCommand("seek", Project: id, TimeMs: time), CancellationToken.None);
                Harness.Wait(seek);
                editor.DesktopShowSection("Script");
                Harness.Pump();
                editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single().CaretOffset = caret;
                if (compact) editor.PauseMedia();
                Harness.Wait(editor.OpenFromProjectsAsync(id + "-second"));
                Harness.Check(State(editor).GetProperty("positionMs").GetInt64() == 0, "Other projects need their own view state.");
                Harness.Wait(editor.OpenFromProjectsAsync(id));
                CheckRestored(editor);
            });
            CheckSession(editor =>
            {
                CheckRestored(editor);
                editor.DesktopShowSection("Video");
                WaitUntil(() => editor.GetVisualDescendants().OfType<TimelineSurface>().Any(surface => surface.IsEffectivelyVisible && surface.ViewStart > 0));
                Harness.Check(!editor.HasUnsavedChanges, "Restoring the playhead and caret must not modify the project.");
            });

            void CheckSession(Action<EditorView> check)
            {
                var editor = new EditorView(new FakeBackend(), settings, compact);
                var window = Harness.Show(editor, compact ? 320 : 1000, 700);
                try
                {
                    Harness.Wait(editor.OpenFromProjectsAsync(id));
                    check(editor);
                }
                finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
            }

            void CheckRestored(EditorView editor)
            {
                var state = State(editor);
                Harness.Check(state.GetProperty("workspace").GetString() == "Script" &&
                    state.GetProperty("positionMs").GetInt64() == time && !state.GetProperty("playing").GetBoolean(),
                    "Reopening must restore the last section and paused time.");
                Harness.Check(editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single().CaretOffset == caret,
                    "Reopening should place the caret back at the last line.");
            }
        }

        static System.Text.Json.JsonElement State(EditorView editor)
        {
            var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(read);
            return System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
        }
    }

    public static void StartNewProjectInScript()
    {
        foreach (var compact in new[] { false, true })
        {
            var settings = AppSettings.Load(Path.Combine(Harness.Directory, $"new-project-{compact}.json"));
            var editor = new EditorView(new FakeBackend(), settings, compact);
            var window = Harness.Show(editor, compact ? 320 : 1000, 700);
            try
            {
                var projects = editor.GetVisualDescendants().OfType<ProjectsView>().Single();
                var create = projects.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Create project");
                Click(window, create);
                var name = projects.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.IsEffectivelyVisible && AutomationProperties.GetName(box) == "Project name");
                var confirm = projects.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Create"));
                Harness.Check(!confirm.IsEnabled, "An empty project name must not enable Create.");
                name.Text = compact ? "First draft mobile" : "First draft desktop";
                Harness.Pump();
                if (compact) Click(window, confirm);
                else window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                WaitUntil(() => editor.HasOpenProject && !projects.IsVisible);
                var placeholder = editor.GetVisualDescendants().OfType<TextBlock>()
                    .Single(label => label.IsEffectivelyVisible && label.Text == "Start writing…");
                var script = editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single();
                if (!compact)
                    WaitUntil(() => window.FocusManager!.GetFocusedElement() == script.TextArea);
                else
                    Click(window, script);
                window.KeyTextInput("# First scene");
                Harness.Pump();
                Harness.Check(script.Text == "# First scene" && !placeholder.IsVisible,
                    "Writing the first line should replace the placeholder and enter the project script.");
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }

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

    public static void ProjectListReturn()
    {
        VerifyReturn(compact: false);
        VerifyReturn(compact: true);

        static void VerifyReturn(bool compact)
        {
            var prefix = compact ? "return-touch-" : "return-desktop-";
            var root = Path.Combine(AppData.Root, "workspaces");
            string Id(int index) => prefix + index.ToString("00");
            for (var index = 0; index < 24; index++)
            {
                var path = Path.Combine(root, Id(index));
                ProjectMetadataStore.Write(path, new(Id(index)));
                if (index == 23) WorkspaceFolders.Remember(path, new("fixture", null, "Linked fixture"));
            }

            var settingsPath = Path.Combine(Harness.Directory, prefix + "settings.json");
            var editor = new EditorView(new FakeBackend(), AppSettings.Load(settingsPath), compact);
            var window = Harness.Show(editor, compact ? 320 : 730, 510);
            try
            {
                var projects = editor.GetVisualDescendants().OfType<ProjectsView>().Single();
                var scroll = projects.GetVisualDescendants().OfType<ScrollViewer>()
                    .Single(viewer => viewer.Content is StackPanel);
                var search = projects.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => AutomationProperties.GetName(box) == "Search projects");
                var filter = projects.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Filters");
                var panel = (StackPanel)((Flyout)filter.Flyout!).Content!;
                panel.Children.OfType<ComboBox>().First().SelectedIndex = 1;
                var apply = panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                    .Single(button => Equals(button.Content, "Apply filters"));
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                search.Text = prefix;
                window.UpdateLayout();
                Harness.Pump();
                var select = Card(9);
                var anchor = Card(10);
                var initialSearch = Position(search);
                scroll.Offset = new Vector(0, Position(select).Y - Position(scroll).Y - 5);
                window.UpdateLayout();
                Harness.Pump();
                var initialAnchor = Position(anchor);
                Harness.Check(scroll.Offset.Y > 0 && Position(search) == initialSearch,
                    "The toolbar must stay visible while scrolling projects.");
                Click(window, select);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (projects.IsVisible && DateTime.UtcNow < deadline) Harness.RunFor(20);
                Harness.Check(!projects.IsVisible, "Open a project from a scrolled list.");
                Harness.Wait(editor.DesktopShowProjectsAsync());
                window.UpdateLayout();
                Harness.RunFor(80);
                Harness.Check(search.Text == prefix && !ProjectButtons().Any(button =>
                    AutomationProperties.GetName(button) == "Open " + Id(23)) && ProjectButtons().Count() == 23,
                    "The query and the device-only filter must survive the round trip, including the updated card.");
                Harness.Check(!search.IsFocused && Math.Abs(Position(Card(10)).Y - initialAnchor.Y) <= 3,
                    $"The same project must be at the same viewport position after recent ordering changes. Before {initialAnchor}, after {Position(Card(10))}.");

                editor.CloseProjects();
                Harness.Wait(editor.DesktopShowProjectsAsync());
                window.UpdateLayout();
                Harness.RunFor(80);
                Harness.Check(Math.Abs(Position(Card(10)).Y - initialAnchor.Y) <= 3,
                    "Closing and reopening Projects must keep the list position.");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Harness.Pump();
                Harness.Check(Math.Abs(Position(Card(10)).Y - initialAnchor.Y) <= 3,
                    "Confirming an unchanged filter must keep the list position.");
                search.Text = Id(22);
                window.UpdateLayout();
                Harness.RunFor(60);
                Harness.Check(scroll.Offset.Y == 0 && ReferenceEquals(ProjectButtons().Single(), Card(22)),
                    "A new search starts at the top of its results.");

                Button Card(int index) => ProjectButtons().Single(button => AutomationProperties.GetName(button) == "Open " + Id(index));
                IEnumerable<Button> ProjectButtons() => scroll.GetVisualDescendants().OfType<Button>()
                    .Where(button => AutomationProperties.GetName(button)?.StartsWith("Open ", StringComparison.Ordinal) == true);
                Point Position(Control control) => control.TranslatePoint(default, window) ?? throw new InvalidOperationException();
            }
            finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
        }
    }
}
