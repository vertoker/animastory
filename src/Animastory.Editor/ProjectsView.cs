using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace Animastory;

internal sealed partial class ProjectsView : UserControl
{
    private const string OpenActionClass = "project-open-action";
    private const int CompactPadding = 12;
    private const int DesktopPadding = 22;
    private readonly EditorView editor;
    private readonly AppSettings settings;
    private readonly WrapPanel recent = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 7 };
    private readonly StackPanel createForm = new() { IsVisible = false };
    private readonly TextBox name = new() { PlaceholderText = "Project name", MaxLength = 120 };
    private readonly Button confirm = EditorStrings.Button("Create", primary: true);
    private readonly StackPanel editForm = new() { IsVisible = false };
    private readonly TextBox editName = new() { PlaceholderText = "Project name", MaxLength = 120 };
    private string? editingId;
    private readonly TextBlock location = EditorTheme.Label(EditorStrings.Get("On this device"));
    private readonly TextBlock feedback = EditorTheme.Label("");
    private readonly TextBlock empty = EditorStrings.Label("Your projects will appear here.");
    private readonly Button back;
    private readonly StackPanel projectHeader;
    private readonly StackPanel listContent;
    private readonly ScrollViewer listScroll;
    private readonly bool compact;
    private IInputPane? inputPane;
    private IStorageFolder? pickedParent;
    private bool busy;

    public ProjectsView(EditorView editor, bool compact, AppSettings settings)
    {
        this.editor = editor;
        this.compact = compact;
        this.settings = settings;
        Focusable = true;
        Background = EditorTheme.Canvas;
        EditorStrings.Bind(name, TextBox.PlaceholderTextProperty, "Project name");
        EditorStrings.Bind(editName, TextBox.PlaceholderTextProperty, "Project name");

        back = EditorStrings.IconButton("Return to editor");
        back.Content = EditorIcons.Create(EditorIcon.Close);
        back.Width = back.Height = compact ? 44 : 40;
        back.MinWidth = back.MinHeight = compact ? 44 : 40;
        back.Padding = new Thickness(0);
        back.Background = Brushes.Transparent;
        AutomationProperties.SetName(back, "Return to editor");
        back.Click += (_, _) => editor.CloseProjects();

        var settingsButton = EditorStrings.Button("Settings");
        settingsButton.Background = Brushes.Transparent;
        settingsButton.Click += (_, _) => editor.ShowSettings();
        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { settingsButton, back }
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        header.Children.Add(EditorTheme.Title(EditorApp.ProductName, 16));
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);

        var create = EditorStrings.Button("Create project", primary: true);
        create.MinHeight = compact ? 44 : 52;
        create.Padding = new Thickness(8, 4);
        EditorStrings.Bind(create, AutomationProperties.NameProperty, "Create project");
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        var openFolder = EditorStrings.Button("Open project");
        openFolder.Classes.Add(OpenActionClass);
        openFolder.MinHeight = create.MinHeight;
        openFolder.Padding = create.Padding;
        EditorStrings.Bind(openFolder, AutomationProperties.NameProperty, "Open project");
        openFolder.HorizontalAlignment = HorizontalAlignment.Stretch;
        openFolder.Click += async (_, _) => await RunAsync(editor.PickExistingProjectAsync);

        var hero = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8,
            Children = { create, openFolder }
        };
        Grid.SetColumn(openFolder, 1);

        var choose = EditorStrings.Button("Choose folder");
        var clear = EditorStrings.Button("Use device");
        clear.IsVisible = false;
        confirm.IsEnabled = false;
        name.TextChanged += (_, _) => confirm.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) && !editor.IsOpeningProject;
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
            Localize();
            clear.IsVisible = false;
        };
        confirm.Click += async (_, _) => await ConfirmCreateAsync();
        name.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || !confirm.IsEnabled) return;
            e.Handled = true;
            await ConfirmCreateAsync();
        };
        Task ConfirmCreateAsync() => RunAsync(async () =>
        {
            await editor.CreateProjectAsync(name.Text?.Trim() ?? "", pickedParent);
            name.Clear();
            pickedParent?.Dispose();
            pickedParent = null;
            Localize();
            clear.IsVisible = false;
            createForm.IsVisible = false;
        });
        AutomationProperties.SetName(name, "Project name");
        var createBody = new StackPanel { Spacing = 9, Children =
        {
            EditorStrings.Title("New project", 15),
            name, location,
            new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 6, Children = { choose, clear, confirm } }
        } };
        createForm.Children.Add(EditorTheme.Card(createBody, new Thickness(16), radius: 12));
        var saveDetails = EditorStrings.Button("Save name", primary: true);
        var chooseLogo = EditorStrings.Button("Choose logo");
        var cancelDetails = EditorStrings.Button("Close");
        saveDetails.Click += async (_, _) => await RunAsync(async () =>
        {
            if (editingId is null) return;
            await editor.SetProjectDetailsAsync(editingId, editName.Text ?? "", false);
            editForm.IsVisible = false; Refresh();
        });
        chooseLogo.Click += async (_, _) => await RunAsync(async () =>
        {
            if (editingId is null) return;
            await editor.SetProjectDetailsAsync(editingId, editName.Text ?? "", true); Refresh();
        });
        cancelDetails.Click += (_, _) => editForm.IsVisible = false;
        editForm.Children.Add(EditorTheme.Card(new StackPanel { Spacing = 9, Children =
        {
            EditorStrings.Title("Project settings", 15), editName,
            new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 6, Children = { saveDetails, chooseLogo, cancelDetails } }
        } }, new Thickness(16), radius: 12));
        feedback.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetName(feedback, "Project feedback");
        feedback.Foreground = EditorTheme.DangerText;
        var padding = compact ? CompactPadding : DesktopPadding;
        projectHeader = new StackPanel { Spacing = compact ? 6 : 8, Children = { header, hero } };
        var tools = new StackPanel
        {
            Spacing = 8, MaxWidth = 1050,
            Margin = new Thickness(padding, compact ? 10 : 16, padding, 8),
            Children = { projectHeader, BuildListTools() }
        };
        listContent = new StackPanel
        {
            Spacing = compact ? 8 : 10, MaxWidth = 1050,
            Margin = new Thickness(padding, 0, padding, compact ? 16 : 22),
            Children = { createForm, editForm, feedback, empty, noMatches, recent }
        };
        listScroll = EditorTheme.DialogScroll(listContent);
        listScroll.LayoutUpdated += (_, _) => RestoreListPosition();
        create.Click += (_, _) =>
        {
            createForm.IsVisible = !createForm.IsVisible;
            if (!createForm.IsVisible) return;
            editForm.IsVisible = false;
            listScroll.Offset = default;
            name.Focus();
        };
        Grid.SetRow(listScroll, 1);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { tools, listScroll } };
        SizeChanged += (_, args) =>
        {
            var width = CardWidth(args.NewSize.Width);
            foreach (var card in recent.Children.OfType<Control>()) card.Width = width;
        };
        search.GotFocus += (_, _) => UpdateSearchLayout();
        name.GotFocus += (_, _) => UpdateSearchLayout();
        editName.GotFocus += (_, _) => UpdateSearchLayout();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        if (compact && TopLevel.GetTopLevel(this)?.InputPane is { } pane)
        {
            inputPane = pane;
            pane.StateChanged += OnInputPaneChanged;
            UpdateSearchLayout();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        if (inputPane is not null) inputPane.StateChanged -= OnInputPaneChanged;
        inputPane = null;
        base.OnDetachedFromVisualTree(args);
    }

    private void OnInputPaneChanged(object? sender, InputPaneStateEventArgs args) =>
        UpdateSearchLayout(args.NewState);

    private void UpdateSearchLayout(InputPaneState? state = null)
    {
        if ((state ?? inputPane?.State) != InputPaneState.Open || name.IsFocused || editName.IsFocused)
            projectHeader.IsVisible = true;
        else if (search.IsFocused)
            projectHeader.IsVisible = false;
    }

    public void Localize()
    {
        location.Text = pickedParent?.Name ?? EditorStrings.Get("On this device");
        if (IsVisible) pendingPosition ??= CaptureListPosition();
        projectCards.Clear();
        RenderEntries();
    }

    public void SetOpening(bool opening)
    {
        confirm.IsEnabled = !opening && !string.IsNullOrWhiteSpace(name.Text);
        foreach (var button in this.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains(OpenActionClass)))
            button.IsEnabled = !opening;
    }

    public void Refresh(string? message = null)
    {
        if (IsVisible) pendingPosition ??= CaptureListPosition();
        back.IsVisible = editor.HasOpenProject;
        feedback.Text = message;
        feedback.IsVisible = !string.IsNullOrEmpty(message);
        entries = editor.LocalProjects();
        projectCards.Clear();
        RenderEntries();
    }

    private Control BuildProjectCard(ProjectListEntry entry)
    {
        var (id, folder, metadata, lastOpened, lastUpdated) = entry;
        var title = EditorTheme.Title(metadata.Name, 14);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var label = EditorTheme.Label(folder ?? "", 11);
        label.IsVisible = folder is not null && !string.Equals(folder, metadata.Name, StringComparison.Ordinal);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var opened = EditorTheme.Label(lastOpened is { } time
            ? EditorStrings.Format("Opened {0:g}", time.ToLocalTime())
            : EditorStrings.Get("No opening date recorded"), 11);
        opened.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = new StackPanel
        {
            Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            Children = { title, opened, label }
        };

        var projectGlyph = EditorIcons.Create(EditorIcon.Projects);
        projectGlyph.Width = projectGlyph.Height = 22;
        projectGlyph.Foreground = EditorTheme.Muted;
        projectGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        projectGlyph.VerticalAlignment = VerticalAlignment.Center;
        var visual = new Border
        {
            Width = compact ? 38 : 46, Height = compact ? 38 : 46,
            Background = EditorTheme.Surface, CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
            Child = projectGlyph
        };
        if (metadata.Logo is { } logo)
        {
            try
            {
                using var stream = File.OpenRead(editor.ProjectLogoPath(id, logo));
                visual.Child = new Image { Source = new Bitmap(stream), Stretch = Stretch.UniformToFill };
                visual.ClipToBounds = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        }

        var button = EditorTheme.Button(id, quiet: true);
        button.Classes.Add(OpenActionClass);
        button.IsEnabled = !editor.IsOpeningProject;
        button.MinHeight = 52;
        button.Padding = new Thickness(9, 7, 46, 7);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        body.Children.Add(visual);
        Grid.SetColumn(details, 1);
        body.Children.Add(details);
        button.Content = body;
        AutomationProperties.SetName(button, $"Open {metadata.Name}");
        ToolTip.SetTip(button, lastUpdated is { } updated
            ? $"{metadata.Name}\n{opened.Text}\n{EditorStrings.Format("Project files updated {0:g}", updated.ToLocalTime())}"
            : $"{metadata.Name}\n{opened.Text}");
        button.Click += async (_, _) => await RunAsync(() => editor.OpenFromProjectsAsync(id));

        var more = EditorStrings.IconButton("Project actions", quiet: true);
        more.Content = EditorIcons.Create(EditorIcon.More);
        more.Width = more.Height = compact ? 44 : 40;
        more.MinWidth = more.MinHeight = compact ? 44 : 40;
        more.Padding = new Thickness(0);
        more.VerticalAlignment = VerticalAlignment.Top;
        more.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(more, $"Actions for {metadata.Name}");
        var openProject = EditorStrings.Menu("Open project");
        var openLocation = EditorStrings.Menu("Open project folder");
        var projectSettings = EditorStrings.Menu("Project settings");
        openProject.Click += async (_, _) => await RunAsync(() => editor.OpenFromProjectsAsync(id));
        openLocation.Click += async (_, _) => await RunAsync(() => editor.ShowProjectFolderAsync(id));
        projectSettings.Click += (_, _) =>
        {
            editingId = id;
            editName.Text = metadata.Name;
            createForm.IsVisible = false;
            editForm.IsVisible = true;
            listScroll.Offset = default;
            editName.Focus();
        };
        var actions = new MenuFlyout { ItemsSource = new[] { openProject, openLocation, projectSettings } };
        actions.Opening += (_, _) => openProject.IsEnabled = !editor.IsOpeningProject;
        more.Flyout = actions;

        var grid = new Grid();
        grid.Children.Add(button);
        grid.Children.Add(more);
        return new Border
        {
            Tag = id,
            Background = EditorTheme.Panel, BorderBrush = EditorTheme.Frame,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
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
