using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
using Android.Views;
using AndroidSettings = Android.Provider.Settings;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;
#if DEBUG
using System.Text.Json;
#endif

namespace Animastory.Mobile;

[Application]
public class AndroidHost(IntPtr handle, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<AndroidEditorApp>(handle, ownership)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        EditorApp.UseEditorFonts(base.CustomizeAppBuilder(builder));
}

[Activity(Label = EditorApp.ProductName, Theme = "@style/Theme.AppCompat.NoActionBar", MainLauncher = true, Exported = true,
    ScreenOrientation = ScreenOrientation.Portrait, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    private const int MediaPermissionsRequest = 720;
    private const int MediaSettingsRequest = 721;
    private const string MediaPermissionPreferences = "media-permissions";
    internal static MainActivity? Current { get; private set; }
    private TaskCompletionSource? mediaPermissions;
    private TaskCompletionSource? mediaSettings;

    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        Current = this;
        base.OnCreate(savedInstanceState);
    }

    internal Task RequestMediaPermissionsAsync(string[] permissions, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (mediaPermissions is { } pending) return pending.Task.WaitAsync(cancellation);
        var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mediaPermissions = request;
        try { RequestPermissions(permissions, MediaPermissionsRequest); }
        catch
        {
            mediaPermissions = null;
            throw;
        }
        return request.Task.WaitAsync(cancellation);
    }

    internal bool CanAskForMediaPermission(string permission)
    {
        if (ShouldShowRequestPermissionRationale(permission)) return true;
        using var preferences = GetSharedPreferences(MediaPermissionPreferences, FileCreationMode.Private);
        return preferences?.GetBoolean(permission, false) != true;
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != MediaPermissionsRequest) return;
        using var preferences = GetSharedPreferences(MediaPermissionPreferences, FileCreationMode.Private);
        using var edit = preferences?.Edit();
        for (int i = 0; i < grantResults.Length && i < permissions.Length; i++)
        {
            if (grantResults[i] == Permission.Granted) edit?.Remove(permissions[i]);
            else edit?.PutBoolean(permissions[i], true);
        }
        edit?.Apply();
        var completed = mediaPermissions;
        mediaPermissions = null;
        completed?.TrySetResult();
    }

    internal async Task OpenMediaSettingsAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var uri = global::Android.Net.Uri.Parse($"package:{PackageName}");
        using var intent = new Intent(AndroidSettings.ActionApplicationDetailsSettings, uri);
        var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mediaSettings = request;
        try
        {
            StartActivityForResult(intent, MediaSettingsRequest);
            await request.Task.WaitAsync(cancellation);
        }
        finally { mediaSettings = null; }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != MediaSettingsRequest) return;
        using var preferences = GetSharedPreferences(MediaPermissionPreferences, FileCreationMode.Private);
        using var edit = preferences?.Edit();
        foreach (var permission in preferences?.All?.Keys ?? [])
        {
            if (CheckSelfPermission(permission) == Permission.Granted) edit?.Remove(permission);
        }
        edit?.Apply();
        mediaSettings?.TrySetResult();
    }

    protected override void OnDestroy()
    {
        if (Current == this) Current = null;
        mediaPermissions?.TrySetCanceled();
        mediaPermissions = null;
        mediaSettings?.TrySetCanceled();
        mediaSettings = null;
        base.OnDestroy();
    }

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
#if DEBUG
        var testConfigPath = Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath, "editor-test-config.json");
        if (File.Exists(testConfigPath))
        {
            try
            {
                using var config = JsonDocument.Parse(File.ReadAllText(testConfigPath));
                if (config.RootElement.ValueKind == JsonValueKind.Object &&
                    config.RootElement.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.True)
                    Environment.SetEnvironmentVariable("ANIMASTORY_PROFILE", "1");
                if (config.RootElement.ValueKind == JsonValueKind.Object &&
                    config.RootElement.TryGetProperty("project", out var project) && project.ValueKind == JsonValueKind.String &&
                    config.RootElement.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(project.GetString()) && !string.IsNullOrWhiteSpace(token.GetString()))
                {
                    Environment.SetEnvironmentVariable("ANIMASTORY_PROJECT", project.GetString());
                    Environment.SetEnvironmentVariable("ANIMASTORY_TOKEN", token.GetString());
                    Environment.SetEnvironmentVariable("ANIMASTORY_TEST_LINK", "1");
                }
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
            finally { File.Delete(testConfigPath); }
        }
#endif
        if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = () =>
            {
                try
                {
                    return View = new EditorView(new AndroidMediaBackend(), AppSettings.Load(), compact: true,
                        deviceMedia: new AndroidDeviceMedia());
                }
                finally
                {
#if DEBUG
                    Environment.SetEnvironmentVariable("ANIMASTORY_PROFILE", null);
#endif
                }
            };
        base.OnFrameworkInitializationCompleted();
    }
}
