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
    private readonly StackPanel recent = new() { Spacing = 2 };
    private readonly StackPanel createForm;
    private readonly TextBox name = new() { PlaceholderText = "Project ID", MaxLength = 63 };
    private readonly TextBlock location = EditorTheme.Label("On this device");
    private readonly TextBlock feedback = EditorTheme.Label("");
    private IStorageFolder? pickedParent;
    private bool busy;

    public ProjectsView(EditorView editor, bool compact)
    {
        this.editor = editor;
        var create = EditorTheme.Button("New project", primary: true);
        var openFolder = EditorTheme.Button("Open folder");
        create.Click += (_, _) =>
        {
            createForm!.IsVisible = !createForm.IsVisible;
            if (createForm.IsVisible) name.Focus();
        };
        openFolder.Click += async (_, _) => await RunAsync(editor.PickExistingProjectAsync);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { create, openFolder } };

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
            createForm!.IsVisible = false;
        });
        AutomationProperties.SetName(name, "Project ID");
        var createBody = new StackPanel { Spacing = 8, Children =
        {
            EditorTheme.Title("New project", 15), name, location,
            new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 6, Children = { choose, clear, confirm } }
        } };
        createForm = new StackPanel
        {
            IsVisible = false,
            Children = { EditorTheme.Card(createBody, new Thickness(12), radius: 8) }
        };
        feedback.TextWrapping = TextWrapping.Wrap;
        var list = new StackPanel
        {
            Spacing = 16, Margin = compact ? new Thickness(15, 20) : new Thickness(24, 33),
            MaxWidth = 640, Children = { EditorTheme.Title("Projects", 29), actions, createForm, feedback,
                EditorTheme.Title("On this device", 14), recent }
        };
        Content = EditorTheme.DialogScroll(list);
    }

    public void Refresh(string? message = null)
    {
        feedback.Text = message;
        feedback.IsVisible = !string.IsNullOrEmpty(message);
        recent.Children.Clear();
        var entries = editor.LocalProjects();
        if (entries.Count == 0) recent.Children.Add(EditorTheme.Label("No projects yet."));
        foreach (var (id, location) in entries)
        {
            var title = EditorTheme.Title(id, 13);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var label = EditorTheme.Label(location ?? "Device storage", 11);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var button = EditorTheme.Button(id);
            button.Content = new StackPanel { Spacing = 3, Children = { title, label } };
            button.Padding = new Thickness(12, 8);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, $"Open {id}");
            button.Click += async (_, _) => await RunAsync(() => editor.OpenFromProjectsAsync(id));
            recent.Children.Add(button);
        }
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
