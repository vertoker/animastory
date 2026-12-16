using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;

namespace Animastory;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        EditorApp.UseEditorFonts(AppBuilder.Configure<DesktopApp>().UsePlatformDetect())
            .StartWithClassicDesktopLifetime(args);
}

internal sealed class DesktopApp : EditorApp
{
    private const uint GetClientAreaAnimation = 0x1042;

    protected override bool MotionEnabled => !OperatingSystem.IsWindows() ||
        !SystemParametersInfo(GetClientAreaAnimation, 0, out var animated, 0) || animated != 0;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

    private static WindowIcon LoadIcon()
    {
        var extension = OperatingSystem.IsWindows() ? "ico" : "png";
        using var stream = AssetLoader.Open(new Uri($"avares://Animastory/Assets/Animastory.{extension}"));
        return new WindowIcon(stream);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var media = new DesktopMediaBackend();
            var view = new EditorView(media);
            var automation = new DesktopEditorPipe(view);
            var window = new Window
            {
                Title = EditorApp.ProductName,
                Icon = LoadIcon(),
                Width = 1240,
                Height = 800,
                MinWidth = 810,
                MinHeight = 535,
                ShowActivated = Environment.GetEnvironmentVariable("ANIMASTORY_TEST_ROOT") is null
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
                if (!await view.TryCloseProjectAsync()) { closing = false; return; }
                await automation.DisposeAsync();
                safeToClose = true;
                window.Close();
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
