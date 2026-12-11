using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AnimaStory;

internal sealed class ProjectsView : UserControl
{
    private readonly EditorView editor;
    private readonly WrapPanel recent = new() { Orientation = Orientation.Horizontal, ItemSpacing = 12, LineSpacing = 12 };
    private readonly StackPanel createForm = new() { IsVisible = false };
    private readonly TextBox name = new() { PlaceholderText = "Project ID", MaxLength = 63 };
    private readonly TextBlock location = EditorTheme.Label("On this device");
    private readonly TextBlock feedback = EditorTheme.Label("");
    private readonly TextBlock empty = EditorTheme.Label("Your projects will appear here.");
    private readonly Button back;
    private readonly bool compact;
    private IStorageFolder? pickedParent;
    private bool busy;

    public ProjectsView(EditorView editor, bool compact)
    {
        this.editor = editor;
        this.compact = compact;
        Background = EditorTheme.Canvas;

        back = EditorTheme.Button("Return to editor");
        back.Content = EditorIcons.Create(EditorIcon.Close);
        back.Width = back.Height = compact ? 44 : 40;
        back.MinWidth = back.MinHeight = compact ? 44 : 40;
        back.Padding = new Thickness(0);
        back.Background = Brushes.Transparent;
        AutomationProperties.SetName(back, "Return to editor");
        ToolTip.SetTip(back, "Return to editor");
        back.Click += (_, _) => editor.CloseProjects();

        var settings = EditorTheme.Button("Settings");
        settings.Background = Brushes.Transparent;
        settings.Click += (_, _) => editor.ShowSettings();
        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { settings, back }
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        header.Children.Add(EditorTheme.Title(EditorApp.ProductName, 16));
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);

        var create = EditorTheme.Button("Create project", primary: true);
        create.MinHeight = 44;
        create.HorizontalAlignment = HorizontalAlignment.Left;
        create.Click += (_, _) =>
        {
            createForm.IsVisible = !createForm.IsVisible;
            if (createForm.IsVisible) name.Focus();
        };
        var openFolder = EditorTheme.Button("Open folder");
        openFolder.MinHeight = 44;
        openFolder.Click += async (_, _) => await RunAsync(editor.PickExistingProjectAsync);

        var heroTitle = EditorTheme.Title("Start a project", compact ? 22 : 27);
        var heroActions = new WrapPanel
        {
            Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8,
            Children = { create, openFolder }
        };
        var hero = new Border
        {
            Background = Brush.Parse("#1D3027"), CornerRadius = new CornerRadius(14),
            BorderBrush = Brush.Parse("#344F3D"), BorderThickness = new Thickness(1),
            Padding = compact ? new Thickness(16, 16, 16, 18) : new Thickness(24, 21, 24, 23),
            Child = new StackPanel { Spacing = 10, Children = { heroTitle, heroActions } }
        };

        var choose = EditorTheme.Button("Choose folder");
        var clear = EditorTheme.Button("Use device");
        clear.IsVisible = false;
        var confirm = EditorTheme.Button("Create", primary: true);
        choose.Click += async (_, _) => await RunAsync(async () =>
        {
            var parent = await editor.PickProjectFolderAsync("Choose a parent folder");
            if (parent is null) return;
            pickedParent?.Dispose();
            pickedParent = parent;
            location.Text = parent.Name;
            clear.IsVisible = true;
        });
        clear.Click += (_, _) =>
        {
            pickedParent?.Dispose();
            pickedParent = null;
            location.Text = "On this device";
            clear.IsVisible = false;
        };
        confirm.Click += async (_, _) => await RunAsync(async () =>
        {
            await editor.CreateProjectAsync(name.Text?.Trim() ?? "", pickedParent);
            name.Clear();
            location.Text = "On this device";
            pickedParent?.Dispose();
            pickedParent = null;
            clear.IsVisible = false;
            createForm.IsVisible = false;
        });
        AutomationProperties.SetName(name, "Project ID");
        var createBody = new StackPanel { Spacing = 9, Children =
        {
            EditorTheme.Title("New project", 15),
            EditorTheme.Label("Project ID", 12), name, location,
            new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 6, Children = { choose, clear, confirm } }
        } };
        createForm.Children.Add(EditorTheme.Card(createBody, new Thickness(16), radius: 12));
        feedback.TextWrapping = TextWrapping.Wrap;
        feedback.Foreground = Brush.Parse("#FFB4AB");
        var projectsHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 3, 0, 0) };
        projectsHeader.Children.Add(EditorTheme.Title("Your projects", 18));

        var content = new StackPanel
        {
            Spacing = 14,
            Margin = compact ? new Thickness(16, 18, 16, 24) : new Thickness(30, 22, 30, 30),
            MaxWidth = 1050,
            Children = { header, hero, createForm, feedback, projectsHeader, empty, recent }
        };
        SizeChanged += (_, args) =>
        {
            var side = compact ? 32d : 60d;
            var available = Math.Max(0, Math.Min(1050, args.NewSize.Width - side));
            var columns = compact || available < 590 ? 1 : available < 870 ? 2 : 3;
            var width = Math.Max(100, (available - recent.ItemSpacing * (columns - 1)) / columns);
            foreach (var card in recent.Children.OfType<Control>()) card.Width = width;
        };
        Content = EditorTheme.DialogScroll(content);
    }

    public void Refresh(string? message = null)
    {
        back.IsVisible = editor.HasOpenProject;
        feedback.Text = message;
        feedback.IsVisible = !string.IsNullOrEmpty(message);
        recent.Children.Clear();
        var entries = editor.LocalProjects();
        empty.IsVisible = entries.Count == 0;
        var available = Math.Max(100, Math.Min(1050, Bounds.Width - (compact ? 32 : 60)));
        var columns = compact || available < 590 ? 1 : available < 870 ? 2 : 3;
        var width = Math.Max(100, (available - recent.ItemSpacing * (columns - 1)) / columns);
        foreach (var (id, folder) in entries)
            recent.Children.Add(BuildProjectCard(id, folder, width));
    }

    private Control BuildProjectCard(string id, string? folder, double width)
    {
        var title = EditorTheme.Title(id, 14);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var label = EditorTheme.Label(folder ?? "Device storage", 11);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = new StackPanel
        {
            Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Children = { title, label }
        };

        var projectGlyph = EditorIcons.Create(EditorIcon.Projects);
        projectGlyph.Width = projectGlyph.Height = 22;
        projectGlyph.Foreground = EditorTheme.Accent;
        projectGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        projectGlyph.VerticalAlignment = VerticalAlignment.Center;
        var visual = new Border
        {
            Width = compact ? 54 : 68, Height = compact ? 54 : 68,
            Background = EditorTheme.AccentSurface, CornerRadius = new CornerRadius(10),
            VerticalAlignment = VerticalAlignment.Center,
            Child = projectGlyph
        };

        var button = EditorTheme.Button(id);
        button.Background = Brushes.Transparent;
        button.Padding = new Thickness(12);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        body.Children.Add(visual);
        Grid.SetColumn(details, 1);
        body.Children.Add(details);
        button.Content = body;
        AutomationProperties.SetName(button, $"Open {id}");
        ToolTip.SetTip(button, id);
        button.Click += async (_, _) => await RunAsync(() => editor.OpenFromProjectsAsync(id));

        var more = EditorTheme.Button("Project actions");
        more.Content = EditorIcons.Create(EditorIcon.More);
        more.Width = more.Height = compact ? 44 : 40;
        more.MinWidth = more.MinHeight = compact ? 44 : 40;
        more.Padding = new Thickness(0);
        more.Background = Brushes.Transparent;
        more.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(more, $"Actions for {id}");
        ToolTip.SetTip(more, "Project actions");
        var openProject = new MenuItem { Header = "Open project" };
        var openLocation = new MenuItem { Header = "Open project folder" };
        openProject.Click += async (_, _) => await RunAsync(() => editor.OpenFromProjectsAsync(id));
        openLocation.Click += async (_, _) => await RunAsync(() => editor.ShowProjectFolderAsync(id));
        more.Flyout = new MenuFlyout { ItemsSource = new[] { openProject, openLocation } };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(button);
        Grid.SetColumn(more, 1);
        grid.Children.Add(more);
        return new Border
        {
            Width = width, Background = EditorTheme.Panel, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            ClipToBounds = true, Child = grid
        };
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        feedback.IsVisible = false;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            feedback.Text = error.Message;
            feedback.IsVisible = true;
        }
        finally { busy = false; }
    }
}
