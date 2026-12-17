using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Animastory;

internal sealed record ProjectListEntry(string Id, string? Folder, ProjectMetadata Metadata,
    DateTimeOffset? LastOpened, DateTimeOffset? LastUpdated);

internal sealed partial class ProjectsView
{
    private enum ProjectSort { Recent, Oldest, Name, NameDescending, Updated }
    private enum ProjectLocation { All, Device, Linked }
    private enum ProjectActivity { All, Week, Month, Unrecorded }

    private IReadOnlyList<ProjectListEntry> entries = [];
    private readonly Dictionary<string, Control> projectCards = new(StringComparer.Ordinal);
    private readonly TextBox search = new() { MinWidth = 0, MinHeight = 44, MaxLength = 128 };
    private readonly TextBlock noMatches = EditorStrings.Label("No projects match your search.", 13);
    private ProjectSort order;
    private ProjectLocation storage;
    private ProjectActivity activity;

    private Control BuildListTools()
    {
        EditorStrings.Bind(search, TextBox.PlaceholderTextProperty, "Search projects");
        AutomationProperties.SetName(search, "Search projects");
        search.TextChanged += (_, _) => RenderEntries();

        var sort = ListButton("Sort", EditorIcon.Sort);
        var choices = new[]
        {
            SortChoice("Last opened, newest first", ProjectSort.Recent),
            SortChoice("Last opened, oldest first", ProjectSort.Oldest),
            SortChoice("Project name, A to Z", ProjectSort.Name),
            SortChoice("Project name, Z to A", ProjectSort.NameDescending),
            SortChoice("Project files, recently updated", ProjectSort.Updated)
        };
        var menu = new MenuFlyout { ItemsSource = choices };
        menu.Opening += (_, _) => choices[(int)order].IsChecked = true;
        sort.Flyout = menu;
        var filter = ListButton("Filters", EditorIcon.Filter);
        var location = FilterChoice("All locations", "On this device", "Linked folder");
        var opened = FilterChoice("Any time", "Last 7 days", "Last 30 days", "No opening date recorded");
        var apply = EditorStrings.Button("Apply filters", primary: true);
        var reset = EditorStrings.Button("Clear filters");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                MinWidth = 200, MaxWidth = 270, Spacing = 8,
                Children =
                {
                    EditorStrings.Title("Filters"),
                    EditorStrings.Label("Location"), location,
                    EditorStrings.Label("Last opened"), opened,
                    apply, reset
                }
            }
        };
        flyout.Opening += (_, _) =>
        {
            location.SelectedIndex = (int)storage;
            opened.SelectedIndex = (int)activity;
        };
        void SetFilter(ProjectLocation projectLocation, ProjectActivity projectActivity)
        {
            storage = projectLocation;
            activity = projectActivity;
            WorkspaceToolbar.SetActive(filter, storage != ProjectLocation.All || activity != ProjectActivity.All);
            flyout.Hide();
            RenderEntries();
        }
        apply.Click += (_, _) => SetFilter((ProjectLocation)Math.Max(0, location.SelectedIndex),
            (ProjectActivity)Math.Max(0, opened.SelectedIndex));
        reset.Click += (_, _) => SetFilter(ProjectLocation.All, ProjectActivity.All);
        filter.Flyout = flyout;

        var refresh = ListButton("Refresh", EditorIcon.Refresh);
        refresh.Click += (_, _) => Refresh();
        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 4,
            Children = { search, filter, sort, refresh } };
        Grid.SetColumn(filter, 1);
        Grid.SetColumn(sort, 2);
        Grid.SetColumn(refresh, 3);
        return row;

        MenuItem SortChoice(string label, ProjectSort choice)
        {
            var item = EditorStrings.Menu(label);
            item.ToggleType = MenuItemToggleType.Radio;
            item.GroupName = "project-sort";
            item.Click += (_, _) =>
            {
                order = choice;
                RenderEntries();
            };
            return item;
        }
    }

    private static Button ListButton(string label, EditorIcon icon)
    {
        var button = EditorStrings.IconButton(label, quiet: true);
        button.Content = EditorIcons.Create(icon);
        button.MinWidth = button.MinHeight = 44;
        button.Padding = new Thickness(0);
        EditorStrings.Bind(button, AutomationProperties.NameProperty, label);
        return button;
    }

    private static ComboBox FilterChoice(params string[] labels)
    {
        var items = labels.Select(label =>
        {
            var item = new ComboBoxItem();
            EditorStrings.Bind(item, ContentControl.ContentProperty, label);
            return item;
        }).ToArray();
        return new ComboBox { ItemsSource = items, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    private void RenderEntries()
    {
        var terms = (search.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var culture = EditorStrings.Culture;
        var compare = culture.CompareInfo;
        var names = StringComparer.Create(culture, true);
        var cutoff = DateTimeOffset.UtcNow.AddDays(activity == ProjectActivity.Week ? -7 : -30);

        bool Contains(string? value, string term) =>
            value is not null && compare.IndexOf(value, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        var filtered = entries.Where(entry =>
            (storage == ProjectLocation.All || (entry.Folder is null) == (storage == ProjectLocation.Device)) &&
            (activity switch
            {
                ProjectActivity.All => true,
                ProjectActivity.Unrecorded => entry.LastOpened is null,
                _ => entry.LastOpened >= cutoff
            }) &&
            terms.All(term => Contains(entry.Metadata.Name, term) || Contains(entry.Id, term) || Contains(entry.Folder, term)));
        var sorted = order switch
        {
            ProjectSort.Oldest => filtered.OrderBy(entry => entry.LastOpened is null).ThenBy(entry => entry.LastOpened)
                .ThenBy(entry => entry.Metadata.Name, names),
            ProjectSort.Name => filtered.OrderBy(entry => entry.Metadata.Name, names),
            ProjectSort.NameDescending => filtered.OrderByDescending(entry => entry.Metadata.Name, names),
            ProjectSort.Updated => filtered.OrderByDescending(entry => entry.LastUpdated).ThenBy(entry => entry.Metadata.Name, names),
            _ => filtered.OrderByDescending(entry => entry.LastOpened).ThenBy(entry => entry.Metadata.Name, names)
        };

        recent.Children.Clear();
        var available = Math.Max(100, Math.Min(1050, Bounds.Width - (compact ? 32 : 60)));
        var columns = compact || available < 590 ? 1 : available < 870 ? 2 : 3;
        var width = Math.Max(100, (available - recent.ItemSpacing * (columns - 1)) / columns);
        foreach (var entry in sorted.ThenBy(entry => entry.Id, StringComparer.Ordinal))
        {
            if (!projectCards.TryGetValue(entry.Id, out var card))
                projectCards[entry.Id] = card = BuildProjectCard(entry);
            card.Width = width;
            recent.Children.Add(card);
            if (card is Border { Child: Grid body } &&
                body.Children.OfType<Button>().FirstOrDefault(button => button.Classes.Contains(OpenActionClass)) is { } open)
                open.IsEnabled = !editor.IsOpeningProject;
        }
        empty.IsVisible = entries.Count == 0;
        noMatches.IsVisible = entries.Count != 0 && recent.Children.Count == 0;
    }
}
