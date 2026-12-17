using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;

namespace Animastory;

internal sealed record ProjectListEntry(string Id, string? Folder, ProjectMetadata Metadata,
    DateTimeOffset? LastOpened, DateTimeOffset? LastUpdated);
internal enum ProjectSort { Recent, Oldest, Name, NameDescending, Updated }

internal sealed partial class ProjectsView
{
    private enum ProjectLocation { All, Device, Linked }
    private enum ProjectActivity { All, Week, Month, Unrecorded }
    private readonly record struct ListPosition(double Offset, string? FirstVisibleId, double RelativeY);
    private ListPosition savedPosition;
    private ListPosition? pendingPosition;

    private IReadOnlyList<ProjectListEntry> entries = [];
    private readonly Dictionary<string, Control> projectCards = new(StringComparer.Ordinal);
    private readonly TextBox search = new()
    {
        MinWidth = 0, MinHeight = 44, MaxLength = 128, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly StackPanel noMatches = new() { Spacing = 6, IsVisible = false };
    private ProjectLocation storage;
    private ProjectActivity activity;

    private Control BuildListTools()
    {
        EditorStrings.Bind(search, TextBox.PlaceholderTextProperty, "Search projects");
        AutomationProperties.SetName(search, "Search projects");
        var clearSearch = ListButton("Clear project search", EditorIcon.Close);
        clearSearch.MinWidth = clearSearch.MinHeight = 32;
        clearSearch.Focusable = false;
        clearSearch.IsVisible = false;
        search.InnerRightContent = clearSearch;
        clearSearch.Click += (_, _) => search.Clear();
        search.TextChanged += (_, _) =>
        {
            clearSearch.IsVisible = !string.IsNullOrEmpty(search.Text);
            ApplyListCriteria();
        };
        search.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || string.IsNullOrEmpty(search.Text)) return;
            args.Handled = true;
            search.Clear();
        };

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
        menu.Opening += (_, _) => choices[(int)settings.ProjectSort].IsChecked = true;
        sort.Flyout = menu;
        WorkspaceToolbar.SetActive(sort, settings.ProjectSort != ProjectSort.Recent);
        var filter = ListButton("Filters", EditorIcon.Filter);
        var location = FilterChoice("All locations", "On this device only", "Linked folder");
        var opened = FilterChoice("Any time", "Last 7 days", "Last 30 days", "No opening date recorded");
        var apply = EditorStrings.Button("Apply filters", primary: true);
        var reset = EditorStrings.Button("Reset", quiet: true);
        EditorStrings.Bind(reset, ToolTip.TipProperty, "Clear filters");
        EditorStrings.Bind(reset, AutomationProperties.NameProperty, "Clear filters");
        var filterActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { apply, reset } };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                MinWidth = 200, MaxWidth = 270, Spacing = 8,
                Children =
                {
                    EditorStrings.Label("Location"), location,
                    EditorStrings.Label("Last opened"), opened,
                    filterActions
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
            flyout.Hide();
            if (storage == projectLocation && activity == projectActivity) return;
            storage = projectLocation;
            activity = projectActivity;
            WorkspaceToolbar.SetActive(filter, storage != ProjectLocation.All || activity != ProjectActivity.All);
            ApplyListCriteria();
        }
        apply.Click += (_, _) => SetFilter((ProjectLocation)Math.Max(0, location.SelectedIndex),
            (ProjectActivity)Math.Max(0, opened.SelectedIndex));
        reset.Click += (_, _) => SetFilter(ProjectLocation.All, ProjectActivity.All);
        filter.Flyout = flyout;
        var clearAll = EditorStrings.Button("Reset search and filters", quiet: true);
        clearAll.HorizontalAlignment = HorizontalAlignment.Left;
        clearAll.Click += (_, _) =>
        {
            search.Clear();
            SetFilter(ProjectLocation.All, ProjectActivity.All);
        };
        noMatches.Children.Add(EditorStrings.Label("No matching projects", 13));
        noMatches.Children.Add(clearAll);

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
                if (settings.ProjectSort == choice) return;
                settings.ProjectSort = choice;
                settings.Save();
                WorkspaceToolbar.SetActive(sort, choice != ProjectSort.Recent);
                ApplyListCriteria();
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

    private double CardWidth(double viewWidth)
    {
        var available = Math.Max(100, Math.Min(1050, viewWidth - 2 * (compact ? CompactPadding : DesktopPadding)));
        var columns = compact || available < 590 ? 1 : available < 870 ? 2 : 3;
        return Math.Max(100, (available - recent.ItemSpacing * (columns - 1)) / columns);
    }

    public void ShowList()
    {
        if (!IsVisible) pendingPosition = savedPosition;
        IsVisible = true;
        Refresh();
    }

    public void HideList(string? openedProject = null)
    {
        if (!IsVisible) return;
        savedPosition = pendingPosition ?? CaptureListPosition(openedProject);
        pendingPosition = null;
        IsVisible = false;
    }

    private ListPosition CaptureListPosition(string? openedProject = null)
    {
        var offset = listScroll.Offset.Y;
        if (offset > 0)
        {
            foreach (var card in recent.Children)
            {
                if (card.Tag is not string id || id == openedProject ||
                    card.TranslatePoint(default, listContent) is not { } origin ||
                    origin.Y + card.Bounds.Height <= offset || origin.Y >= offset + listScroll.Viewport.Height)
                    continue;
                return new(offset, id, origin.Y - offset);
            }
        }
        return new(offset, null, 0);
    }

    private void RestoreListPosition()
    {
        if (!IsVisible || pendingPosition is not { } position || listScroll.Viewport.Height <= 0) return;
        // A refresh can reorder cards before the scroll extent has been measured again.
        pendingPosition = null;
        var offset = position.Offset;
        if (position.FirstVisibleId is { } id && projectCards.TryGetValue(id, out var card) &&
            card.Parent == recent && card.TranslatePoint(default, listContent) is { } origin)
            offset = origin.Y - position.RelativeY;
        listScroll.Offset = new Vector(0, Math.Clamp(offset, 0, Math.Max(0, listScroll.Extent.Height - listScroll.Viewport.Height)));
    }

    private void ApplyListCriteria()
    {
        pendingPosition = default(ListPosition);
        RenderEntries();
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
        var sorted = settings.ProjectSort switch
        {
            ProjectSort.Oldest => filtered.OrderBy(entry => entry.LastOpened is null).ThenBy(entry => entry.LastOpened)
                .ThenBy(entry => entry.Metadata.Name, names),
            ProjectSort.Name => filtered.OrderBy(entry => entry.Metadata.Name, names),
            ProjectSort.NameDescending => filtered.OrderByDescending(entry => entry.Metadata.Name, names),
            ProjectSort.Updated => filtered.OrderByDescending(entry => entry.LastUpdated).ThenBy(entry => entry.Metadata.Name, names),
            _ => filtered.OrderByDescending(entry => entry.LastOpened).ThenBy(entry => entry.Metadata.Name, names)
        };

        recent.Children.Clear();
        var width = CardWidth(Bounds.Width);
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
