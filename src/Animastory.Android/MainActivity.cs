using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Android.Views;
using AndroidSettings = Android.Provider.Settings;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;

namespace Animastory.Mobile;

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
    public override bool DispatchKeyEvent(KeyEvent? keyEvent)
    {
        if (keyEvent?.KeyCode != Keycode.Back || !OperatingSystem.IsAndroidVersionAtLeast(24))
            return base.DispatchKeyEvent(keyEvent);
        if (keyEvent.Action != KeyEventActions.Up || keyEvent.IsCanceled) return true;

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && Window is { } window &&
            window.DecorView.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime()) == true)
        {
            window.InsetsController?.Hide(WindowInsets.Type.Ime());
            return true;
        }

        // Route physical Back through Android navigation without also sending Escape to Avalonia.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) OnBackPressedDispatcher.OnBackPressed();
        else base.OnBackPressed();
        return true;
    }

    protected override void OnPause()
    {
        if (Avalonia.Application.Current is AndroidEditorApp app) app.View?.PauseMedia();
        base.OnPause();
    }
}

public sealed class AndroidEditorApp : EditorApp
{
    protected override bool MotionEnabled => AndroidSettings.Global.GetFloat(
        global::Android.App.Application.Context.ContentResolver!, AndroidSettings.Global.AnimatorDurationScale, 1) > 0;

    internal EditorView? View { get; private set; }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = () => View = new EditorView(new AndroidMediaBackend(), compact: true);
        base.OnFrameworkInitializationCompleted();
    }
}
