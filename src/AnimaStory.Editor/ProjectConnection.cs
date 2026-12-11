using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Bcrdt;

namespace AnimaStory;

public sealed class ProjectConnection : IAsyncDisposable
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly BcrdtCollaborationService service;
    private readonly FileStream? storageLock;

    private ProjectConnection(BcrdtCollaborationService service, BcrdtCollaborativeDocument shared, FileStream? storageLock,
        WorkspaceTimeline? timeline, ProjectSession session, DocumentExchangeActivity exchangeActivity)
    {
        this.service = service;
        this.storageLock = storageLock;
        Shared = shared;
        Project = new StoryboardDocument(shared.Crdt, session);
        Timeline = timeline;
        Session = session;
        ExchangeActivity = exchangeActivity;
    }

    public BcrdtCollaborativeDocument Shared { get; }
    public StoryboardDocument Project { get; }
    public WorkspaceTimeline? Timeline { get; }
    public ProjectSession Session { get; }
    public DocumentExchangeActivity ExchangeActivity { get; }

    public static async Task<ProjectConnection> OpenAsync(string address, string id, string token, CancellationToken cancellationToken = default, string? cacheRoot = null, string? workspaceDirectory = null)
    {
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)))
            throw new ArgumentException("Enter an HTTPS origin or a loopback HTTP address for a tunnel.", nameof(address));

        ValidateProjectId(id);

        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "api/session/" + id));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("The server rejected the access token.");
        response.EnsureSuccessStatusCode();

        var transport = new BcrdtWebSocketTransportFactory(uri + "ws/{documentId}",
            socket => socket.SetRequestHeader("Authorization", "Bearer " + token))
        {
            ConnectTimeout = TimeSpan.FromSeconds(10)
        };
        if (workspaceDirectory is null && cacheRoot is not null)
        {
            var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri + "\n" + id + "\n" + token)));
            workspaceDirectory = Path.Combine(cacheRoot, scope);
        }
        MediaTransfer? media = null;
        if (workspaceDirectory is not null)
        {
            using var session = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
            if (session.RootElement.TryGetProperty("media", out var capability) && capability.TryGetInt32(out var version) && version == 1)
                media = new MediaTransfer(uri, id, token);
        }
        return await OpenReplicaAsync(id, transport, workspaceDirectory, cancellationToken, media);
    }

    public static Task<ProjectConnection> OpenLocalAsync(string id, string workspaceDirectory, CancellationToken cancellationToken = default)
    {
        ValidateProjectId(id);
        return OpenReplicaAsync(id, null, workspaceDirectory, cancellationToken);
    }

    internal static void ValidateProjectId(string id)
    {
        if (id.Length is < 1 or > 63 || !char.IsAsciiLetterOrDigit(id[0]) ||
            id.Any(ch => ch is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Use lowercase ASCII letters, digits and hyphens for the project ID.", nameof(id));
    }

    private static async Task<ProjectConnection> OpenReplicaAsync(string id, IBcrdtTransportFactory? transport,
        string? directory, CancellationToken cancellationToken, MediaTransfer? media = null)
    {
        FileStream? storageLock = null;
        BcrdtFileSystemDocumentStore? store = null;
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
            try
            {
                storageLock = File.Open(Path.Combine(directory, "writer.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception)
            {
                throw new IOException("The local project cache is busy or unavailable.", exception);
            }
            store = new BcrdtFileSystemDocumentStore(directory);
        }
        var exchangeActivity = new DocumentExchangeActivity();
        if (transport is not null) transport = new ObservedDocumentTransportFactory(transport, exchangeActivity);
        var service = new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, store);
        try
        {
            var shared = await service.OpenAsync(id, cancellationToken: cancellationToken);
            var session = await ProjectSession.OpenAsync(shared, cancellationToken);
            var timeline = directory is null ? null : await WorkspaceTimeline.OpenAsync(shared, directory, media, session, cancellationToken);
            return new ProjectConnection(service, shared, storageLock, timeline, session, exchangeActivity);
        }
        catch
        {
            try { await service.DisposeAsync(); }
            finally { storageLock?.Dispose(); }
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Timeline is not null) await Timeline.DisposeAsync();
            await Session.DisposeAsync();
            await Shared.FlushAsync();
        }
        finally
        {
            try { await service.DisposeAsync(); }
            finally { storageLock?.Dispose(); }
        }
    }
}
