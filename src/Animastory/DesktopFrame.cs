using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Animastory;

internal static class DesktopFrame
{
    private const uint InputLanguageChanged = 0x0051;

    public static Control Build(Window window, EditorView editor)
    {
        // Keep the Windows-drawn caption buttons and their native system behavior.
        window.ExtendClientAreaToDecorationsHint = true;
        window.WindowDecorations = WindowDecorations.Full;
        window.ExtendClientAreaTitleBarHeightHint = 37;
        WindowDrawnDecorations.SetTitleBarDecorations(window, TitleBarDecorations.All & ~TitleBarDecorations.Title);
        Win32Properties.AddWndProcHookCallback(window, (nint _, uint message, nint wParam, nint lParam, ref bool handled) =>
        {
            if (message == InputLanguageChanged)
                Dispatcher.UIThread.Post(editor.DesktopKeyboardLayoutChanged, DispatcherPriority.Input);
            return 0;
        });
        window.Activated += (_, _) => editor.DesktopKeyboardLayoutChanged();
        var restoreState = WindowState.Normal;
        void ToggleFullScreen()
        {
            if (window.WindowState == WindowState.FullScreen) window.WindowState = restoreState;
            else
            {
                restoreState = window.WindowState;
                window.WindowState = WindowState.FullScreen;
            }
        }
        editor.DesktopFullScreenAction = ToggleFullScreen;
        window.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (editor.DesktopTryFullScreen(args)) args.Handled = true;
        }, RoutingStrategies.Bubble);

        MenuItem Item(string title, Action run)
        {
            var item = EditorStrings.Menu(title);
            item.Click += (_, _) => run();
            return item;
        }
        var file = EditorStrings.Menu("File");
        file.Items.Add(Item("Projects", async () => await editor.DesktopShowProjectsAsync()));
        var open = Item("Open Project…", async () => await editor.DesktopOpenFolderAsync());
        file.Items.Add(open);
        var save = Item("Save to folder…", async () => await editor.DesktopSaveToFolderAsync());
        file.Items.Add(save);
        file.Items.Add(new Separator());
        file.Items.Add(Item("Settings", editor.DesktopShowSettings));
        file.Items.Add(Item("Exit", window.Close));
        file.SubmenuOpened += (_, _) =>
        {
            open.IsEnabled = editor.DesktopCanOpenProject;
            save.IsEnabled = editor.DesktopHasProject;
        };

        var edit = EditorStrings.Menu("Edit");
        var undo = Item("Undo", editor.DesktopUndo);
        var redo = Item("Redo", editor.DesktopRedo);
        var selectAll = Item("Select all", editor.DesktopSelectAll);
        edit.Items.Add(undo);
        edit.Items.Add(redo);
        edit.Items.Add(new Separator());
        edit.Items.Add(selectAll);
        edit.SubmenuOpened += (_, _) =>
        {
            undo.IsEnabled = editor.DesktopHasProject && editor.CanUndoEdit;
            redo.IsEnabled = editor.DesktopHasProject && editor.CanRedoEdit;
            selectAll.IsEnabled = editor.DesktopCanEditScript;
        };

        var view = EditorStrings.Menu("View");
        foreach (var section in new[] { "Media", "Script", "Video", "Export" })
            view.Items.Add(Item(section, () => editor.DesktopShowSection(section)));
        var fullScreen = Item("Toggle full screen", ToggleFullScreen);
        view.Items.Add(new Separator());
        view.Items.Add(fullScreen);
        view.SubmenuOpened += (_, _) =>
        {
            foreach (var item in view.Items.OfType<MenuItem>())
                if (item != fullScreen) item.IsEnabled = editor.DesktopHasProject;
        };
        var help = EditorStrings.Menu("Help");
        help.Items.Add(Item($"About {EditorApp.ProductName}", async () =>
        {
            var dialog = new Window
            {
                Title = EditorStrings.Get($"About {EditorApp.ProductName}"), Width = 340, Height = 170, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(22), Spacing = 10,
                    Children = { EditorTheme.Title(EditorApp.ProductName, 20), EditorStrings.Label("Collaborative video and story editor") } }
            };
            await dialog.ShowDialog(window);
        }));
        var menu = new Menu { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { file, edit, view, help } };
        WindowDecorationProperties.SetElementRole(menu, WindowDecorationsElementRole.User);
        var drag = new Border { Background = Brushes.Transparent };
        WindowDecorationProperties.SetElementRole(drag, WindowDecorationsElementRole.TitleBar);
        var settings = editor.DesktopSettingsButton;
        settings.MinHeight = 0;
        settings.Height = 33;
        settings.MinWidth = 42;
        settings.VerticalAlignment = VerticalAlignment.Center;
        WindowDecorationProperties.SetElementRole(settings, WindowDecorationsElementRole.User);
        var product = EditorTheme.Title(EditorApp.ProductName, 12);
        var dirty = EditorTheme.Title("*", 14);
        dirty.Foreground = Brush.Parse("#E3BC77");
        dirty.IsVisible = false;
        editor.ProjectSaveStatusChanged += () =>
        {
            dirty.IsVisible = editor.HasUnsavedChanges;
            ToolTip.SetTip(dirty, editor.DirtyStatusText);
        };
        var brand = new StackPanel { Margin = new Thickness(12, 0, 7, 0), Spacing = 3,
            Orientation = Orientation.Horizontal, Children = { product, dirty } };
        var header = new Grid { Height = 37, Background = EditorTheme.Canvas,
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,186") };
        Grid.SetColumnSpan(drag, 5);
        header.Children.Add(drag);
        header.Children.Add(brand);
        Grid.SetColumn(menu, 1);
        header.Children.Add(menu);
        Grid.SetColumn(settings, 3);
        header.Children.Add(settings);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = EditorTheme.Canvas };
        Grid.SetRow(editor, 1);
        root.Children.Add(header);
        root.Children.Add(editor);
        return root;
    }
}
