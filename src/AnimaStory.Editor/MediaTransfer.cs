using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace AnimaStory;

internal sealed class MediaTransfer(Uri origin, string project, string token)
{
    private const int UploadChunk = 768 * 1024;
    private const int DownloadChunk = 2 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(30) };

    public static bool IsHash(string value) => value.Length == 64 &&
        value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static async Task<string> HashAsync(string path, CancellationToken cancel)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancel));
    }

    // Returns false while the other device is still publishing the source.
    public async Task<bool> ExchangeAsync(string hash, string path, CancellationToken cancel, Action<bool>? transferring = null)
    {
        using var head = Request(HttpMethod.Head, hash);
        using var response = await Http.SendAsync(head, cancel);
        response.EnsureSuccessStatusCode();
        var complete = IsComplete(response);
        if (File.Exists(path))
        {
            if (!complete) { transferring?.Invoke(true); await UploadAsync(hash, path, ReadOffset(response), cancel); }
            return true;
        }
        if (!complete) return false;
        transferring?.Invoke(false);
        await DownloadAsync(hash, path, ReadOffset(response), cancel);
        return true;
    }

    private async Task UploadAsync(string hash, string path, long offset, CancellationToken cancel)
    {
        await using var input = File.OpenRead(path);
        var length = input.Length;
        var buffer = new byte[UploadChunk];
        while (true)
        {
            if (offset > length) throw new InvalidDataException("The server returned an invalid upload offset.");
            input.Position = offset;
            var count = (int)Math.Min(buffer.Length, length - offset);
            await input.ReadExactlyAsync(buffer.AsMemory(0, count), cancel);
            using var patch = Request(HttpMethod.Patch, hash);
            patch.Content = new ByteArrayContent(buffer, 0, count);
            patch.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");
            patch.Headers.Add("Upload-Offset", offset.ToString(CultureInfo.InvariantCulture));
            patch.Headers.Add("Upload-Length", length.ToString(CultureInfo.InvariantCulture));
            using var response = await Http.SendAsync(patch, cancel);
            if (response.StatusCode != HttpStatusCode.Conflict) response.EnsureSuccessStatusCode();
            if (IsComplete(response)) return;
            var next = ReadOffset(response);
            if (next == offset) throw new IOException("Upload did not advance. It will be retried.");
            offset = next;
        }
    }

    private async Task DownloadAsync(string hash, string path, long length, CancellationToken cancel)
    {
        if (length <= 0) throw new InvalidDataException("The server returned an invalid media length.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".download";
        await using (var output = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            if (output.Length > length) output.SetLength(0);
            output.Position = output.Length;
            while (output.Position < length)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                var end = Math.Min(output.Position + DownloadChunk, length) - 1;
                using var get = Request(HttpMethod.Get, hash);
                get.Headers.Range = new RangeHeaderValue(output.Position, end);
                using var response = await Http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode != HttpStatusCode.PartialContent || range?.Unit != "bytes" ||
                    range.From != output.Position || range.To != end || range.Length != length ||
                    response.Content.Headers.ContentLength != end - output.Position + 1)
                    throw new IOException("The server returned an invalid media range.");
                await response.Content.CopyToAsync(output, timeout.Token);
                if (output.Position != end + 1) throw new IOException("The media range was interrupted.");
            }
        }
        if (await HashAsync(partial, cancel) != hash)
        {
            File.Delete(partial);
            throw new InvalidDataException("The downloaded media failed its SHA-256 check.");
        }
        if (!File.Exists(path)) File.Move(partial, path);
        else File.Delete(partial);
    }

    private HttpRequestMessage Request(HttpMethod method, string hash)
    {
        var request = new HttpRequestMessage(method, new Uri(origin, $"api/projects/{project}/media/{hash}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static bool IsComplete(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Upload-Complete", out var values) && values.FirstOrDefault() == "1";

    private static long ReadOffset(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Upload-Offset", out var values) &&
            long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var offset)) return offset;
        throw new InvalidDataException("The server did not report a valid media offset.");
    }
}
