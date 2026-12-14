using Avalonia;
using Avalonia.Media.Imaging;

namespace Animastory;

internal static class MediaImages
{
    public static bool IsImageName(string name) => Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    public static async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellation)
    {
        await Task.Run(() => { cancellation.ThrowIfCancellationRequested(); using var bitmap = new Bitmap(path); cancellation.ThrowIfCancellationRequested(); }, cancellation);
        return new MediaInfo(MediaKind.Video, 5000, false, IsStill: true);
    }

    public static Task<MediaPreview> AnalyzeAsync(string path, CancellationToken cancellation) => Task.Run(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        Bitmap bitmap = new(path);
        try
        {
            var size = bitmap.PixelSize;
            var largest = Math.Max(size.Width, size.Height);
            if (largest > 1920)
            {
                var scaled = bitmap.CreateScaledBitmap(new PixelSize(Math.Max(1, size.Width * 1920 / largest),
                    Math.Max(1, size.Height * 1920 / largest)), BitmapInterpolationMode.HighQuality);
                bitmap.Dispose();
                bitmap = scaled;
            }
            cancellation.ThrowIfCancellationRequested();
            return new MediaPreview([bitmap], []);
        }
        catch { bitmap.Dispose(); throw; }
    }, cancellation);
}
