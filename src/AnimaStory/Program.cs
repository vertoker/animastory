using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace AnimaStory;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        EditorApp.UseEditorFonts(AppBuilder.Configure<DesktopApp>().UsePlatformDetect())
            .StartWithClassicDesktopLifetime(args);
}

internal sealed class DesktopApp : EditorApp
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var media = new DesktopMediaBackend();
            var view = new EditorView(media);
            var automation = new DesktopEditorPipe(view);
            var window = new Window
            {
                Title = "AnimaStory",
                Width = 1240,
                Height = 800,
                MinWidth = 810,
                MinHeight = 535
            };
            window.Content = OperatingSystem.IsWindows() ? DesktopFrame.Build(window, view) : view;
            var safeToClose = false;
            var closing = false;
            window.Closing += async (_, args) =>
            {
                if (safeToClose) return;
                args.Cancel = true;
                if (closing) return;
                closing = true;
                await automation.DisposeAsync();
                await view.CloseProjectAsync();
                media.Dispose();
                safeToClose = true;
                window.Close();
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
