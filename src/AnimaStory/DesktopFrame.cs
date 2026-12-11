using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal static class DesktopFrame
{
    public static Control Build(Window window, EditorView editor)
    {
        // Keep the Windows-drawn caption buttons and their native system behavior.
        window.ExtendClientAreaToDecorationsHint = true;
        window.WindowDecorations = WindowDecorations.Full;
        window.ExtendClientAreaTitleBarHeightHint = 37;

        MenuItem Item(string title, Action run)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => run();
            return item;
        }
        var file = new MenuItem { Header = "File" };
        file.Items.Add(Item("Projects", async () => await editor.DesktopShowProjectsAsync()));
        file.Items.Add(Item("Open folder…", async () => await editor.DesktopOpenFolderAsync()));
        var save = Item("Save to folder…", async () => await editor.DesktopSaveToFolderAsync());
        file.Items.Add(save);
        file.Items.Add(new Separator());
        file.Items.Add(Item("Settings", editor.DesktopShowSettings));
        file.Items.Add(Item("Exit", window.Close));
        file.SubmenuOpened += (_, _) => save.IsEnabled = editor.DesktopHasProject;

        var edit = new MenuItem { Header = "Edit" };
        var undo = Item("Undo", editor.DesktopUndo);
        var redo = Item("Redo", editor.DesktopRedo);
        var selectAll = Item("Select all", editor.DesktopSelectAll);
        edit.Items.Add(undo);
        edit.Items.Add(redo);
        edit.Items.Add(new Separator());
        edit.Items.Add(selectAll);
        edit.SubmenuOpened += (_, _) => undo.IsEnabled = redo.IsEnabled = selectAll.IsEnabled = editor.DesktopCanEditScript;

        var view = new MenuItem { Header = "View" };
        foreach (var section in new[] { "Media", "Script", "Video" })
            view.Items.Add(Item(section, () => editor.DesktopShowSection(section)));
        view.SubmenuOpened += (_, _) =>
        {
            foreach (var item in view.Items.OfType<MenuItem>()) item.IsEnabled = editor.DesktopHasProject;
        };
        var help = new MenuItem { Header = "Help" };
        help.Items.Add(Item("About Animastery", async () =>
        {
            var dialog = new Window
            {
                Title = "About Animastery", Width = 340, Height = 170, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(22), Spacing = 10,
                    Children = { EditorTheme.Title("Animastery", 20), EditorTheme.Label("Collaborative video and story editor") } }
            };
            await dialog.ShowDialog(window);
        }));
        var menu = new Menu { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { file, edit, view, help } };
        WindowDecorationProperties.SetElementRole(menu, WindowDecorationsElementRole.User);
        var drag = new Border { Background = Brushes.Transparent };
        WindowDecorationProperties.SetElementRole(drag, WindowDecorationsElementRole.TitleBar);
        var header = new Grid { Height = 37, Background = EditorTheme.Canvas,
            ColumnDefinitions = new ColumnDefinitions("160,Auto,*,150") };
        Grid.SetColumnSpan(drag, 4);
        header.Children.Add(drag);
        Grid.SetColumn(menu, 1);
        header.Children.Add(menu);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = EditorTheme.Canvas };
        Grid.SetRow(editor, 1);
        root.Children.Add(header);
        root.Children.Add(editor);
        return root;
    }
}
