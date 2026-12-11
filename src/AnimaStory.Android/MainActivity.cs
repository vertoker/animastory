using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;

namespace AnimaStory.Mobile;

[Application]
public class AndroidHost(IntPtr handle, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<AndroidEditorApp>(handle, ownership)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        EditorApp.UseEditorFonts(base.CustomizeAppBuilder(builder));
}

[Activity(Label = EditorApp.ProductName, Theme = "@style/Theme.AppCompat.NoActionBar", MainLauncher = true, Exported = true, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnPause()
    {
        if (Avalonia.Application.Current is AndroidEditorApp app) app.View?.PauseMedia();
        base.OnPause();
    }
}

public sealed class AndroidEditorApp : EditorApp
{
    internal EditorView? View { get; private set; }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = () => View = new EditorView(new AndroidMediaBackend(), compact: true);
        base.OnFrameworkInitializationCompleted();
    }
}
