using Android;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using AndroidUri = Android.Net.Uri;

namespace Animastory.Mobile;

internal sealed class AndroidDeviceMedia : IDeviceMediaSource
{
    private const string SelectedPhotos = "android.permission.READ_MEDIA_VISUAL_USER_SELECTED";
    private readonly Context context = global::Android.App.Application.Context;

    public Task RequestAccessAsync(CancellationToken cancellation)
    {
        var activity = GetActivity();
        var request = MissingPermissions().Where(permission => CanRequest(activity, permission)).ToList();
        if (request.Count == 0) return Task.CompletedTask;
        if (OperatingSystem.IsAndroidVersionAtLeast(34) &&
            (request.Contains(Manifest.Permission.ReadMediaImages) || request.Contains(Manifest.Permission.ReadMediaVideo)))
            request.Add(SelectedPhotos);
        return activity.RequestMediaPermissionsAsync(request.ToArray(), cancellation);
    }

    public Task OpenAccessSettingsAsync(CancellationToken cancellation) => GetActivity().OpenMediaSettingsAsync(cancellation);

    public Task<DeviceMediaCatalog> LoadAsync(CancellationToken cancellation)
    {
        var activity = GetActivity();
        var missing = MissingPermissions();
        var requestable = missing.Count(permission => CanRequest(activity, permission));
        return ReadCatalogAsync(requestable > 0, requestable < missing.Length, cancellation);
    }

    private Task<DeviceMediaCatalog> ReadCatalogAsync(bool canRequestAccess, bool canOpenSettings, CancellationToken cancellation) => Task.Run(() =>
    {
        var resolver = context.ContentResolver ?? throw new InvalidOperationException(EditorStrings.Get("Media access is unavailable."));
        var entries = new List<(DeviceMediaFile File, long Modified)>();
        Read(MediaStore.Video.Media.ExternalContentUri, DeviceMediaKind.Video);
        Read(MediaStore.Audio.Media.ExternalContentUri, DeviceMediaKind.Audio);
        Read(MediaStore.Images.Media.ExternalContentUri, DeviceMediaKind.Images);
        return new DeviceMediaCatalog(entries.OrderByDescending(entry => entry.Modified)
            .ThenBy(entry => entry.File.File.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.File.Id, StringComparer.Ordinal).Select(entry => entry.File).ToArray(),
            canRequestAccess, canOpenSettings);

        void Read(AndroidUri? collection, DeviceMediaKind kind)
        {
            cancellation.ThrowIfCancellationRequested();
            if (collection is null) return;
            var hasFolder = OperatingSystem.IsAndroidVersionAtLeast(29);
            string[] columns = hasFolder ? ["_id", "_display_name", "date_modified", "relative_path"]
                : ["_id", "_display_name", "date_modified"];
            try
            {
                using var rows = resolver.Query(collection, columns, null, null, null);
                if (rows is null) return;
                while (rows.MoveToNext())
                {
                    cancellation.ThrowIfCancellationRequested();
                    var name = rows.GetString(1);
                    if (string.IsNullOrWhiteSpace(name) || kind == DeviceMediaKind.Images && !MediaImages.IsImageName(name)) continue;
                    var folder = hasFolder ? rows.GetString(3)?.TrimEnd('/') ?? "" : "";
                    using var uri = ContentUris.WithAppendedId(collection, rows.GetLong(0));
                    var id = uri.ToString()!;
                    var file = new MediaImportFile(name, token => Task.Run(() =>
                    {
                        using var selected = AndroidUri.Parse(id)!;
                        return resolver.OpenInputStream(selected) ?? throw new IOException(EditorStrings.Get("Could not open the media file."));
                    }, token));
                    entries.Add((new DeviceMediaFile(id, file, kind, folder), rows.GetLong(2)));
                }
            }
            catch (Java.Lang.SecurityException) when (MissingPermissions().Length > 0)
            {
                // Other collections can remain readable after a partial grant.
            }
        }
    }, cancellation);

    private static MainActivity GetActivity() =>
        MainActivity.Current ?? throw new InvalidOperationException(EditorStrings.Get("Media access is unavailable."));

    private bool CanRequest(MainActivity activity, string permission) =>
        activity.CanAskForMediaPermission(permission) ||
        OperatingSystem.IsAndroidVersionAtLeast(34) &&
        (permission == Manifest.Permission.ReadMediaImages || permission == Manifest.Permission.ReadMediaVideo) &&
        context.CheckSelfPermission(SelectedPhotos) == Permission.Granted;

    private string[] MissingPermissions()
    {
        string[] permissions = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? [Manifest.Permission.ReadMediaImages, Manifest.Permission.ReadMediaVideo, Manifest.Permission.ReadMediaAudio]
            : [Manifest.Permission.ReadExternalStorage];
        return permissions.Where(permission => context.CheckSelfPermission(permission) != Permission.Granted).ToArray();
    }
}
