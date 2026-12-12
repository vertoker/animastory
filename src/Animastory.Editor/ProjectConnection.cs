using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Bcrdt;

namespace Animastory;

public sealed class ProjectConnection : IAsyncDisposable
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly BcrdtCollaborationService service;
    private readonly FileStream? storageLock;
    private readonly string? checkpointToken;

    private ProjectConnection(BcrdtCollaborationService service, BcrdtCollaborativeDocument shared, FileStream? storageLock,
        WorkspaceTimeline? timeline, ProjectSession session, DocumentExchangeActivity exchangeActivity,
        Uri? server, string? checkpointToken)
    {
        this.service = service;
        this.storageLock = storageLock;
        Shared = shared;
        Project = new StoryboardDocument(shared.Crdt, session);
        Timeline = timeline;
        Session = session;
        ExchangeActivity = exchangeActivity;
        Server = server;
        this.checkpointToken = checkpointToken;
    }

    public BcrdtCollaborativeDocument Shared { get; }
    public StoryboardDocument Project { get; }
    public WorkspaceTimeline? Timeline { get; }
    public ProjectSession Session { get; }
    public DocumentExchangeActivity ExchangeActivity { get; }
    public Uri? Server { get; }
    public bool CanConfirmServerSave => checkpointToken is not null;

    public static Task<ProjectConnection> OpenAsync(string address, string id, string token, CancellationToken cancellationToken = default, string? cacheRoot = null, string? workspaceDirectory = null) =>
        OpenServerAsync(address, id, token, cancellationToken, cacheRoot, workspaceDirectory);

    internal static async Task<ProjectConnection> OpenServerAsync(string address, string id, string token, CancellationToken cancellationToken,
        string? cacheRoot = null, string? workspaceDirectory = null, Func<Task>? beforeStorage = null)
    {
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)))
            throw new ArgumentException("Enter an HTTPS origin or a loopback HTTP address for a tunnel.", nameof(address));

        ValidateProjectId(id);

        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "api/session/" + id));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, cancellationToken); }
        catch (Exception error) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Project opening was canceled.", error, cancellationToken);
        }
        using var ownedResponse = response;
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
        using var session = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
        bool Supports(string capability) => session.RootElement.TryGetProperty(capability, out var value) &&
            value.TryGetInt32(out var version) && version == 1;
        if (workspaceDirectory is not null)
        {
            if (Supports("media"))
                media = new MediaTransfer(uri, id, token);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (beforeStorage is not null) await beforeStorage();
        return await OpenReplicaAsync(id, transport, workspaceDirectory, cancellationToken, media, uri,
            Supports("checkpoint") ? token : null);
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
        string? directory, CancellationToken cancellationToken, MediaTransfer? media = null, Uri? server = null,
        string? checkpointToken = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
            return new ProjectConnection(service, shared, storageLock, timeline, session, exchangeActivity, server, checkpointToken);
        }
        catch
        {
            try { await service.DisposeAsync(); }
            finally { storageLock?.Dispose(); }
            throw;
        }
    }

    internal async Task<bool> IsSavedOnServerAsync(string id, CancellationToken cancellation)
    {
        if (Server is null || checkpointToken is null || Shared.Sync is not { } sync || !Shared.IsSynced)
            return false;
        var target = await sync.InvokeAsync(() => BcrdtSnapshot.Capture(Shared.Crdt), cancellation);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Server, $"api/session/{id}/checkpoint"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", checkpointToken);
        using var response = await Http.SendAsync(request, cancellation);
        if (!response.IsSuccessStatusCode) return false;
        var saved = BcrdtSnapshot.Decode(await response.Content.ReadAsByteArrayAsync(cancellation));
        return CoversCheckpoint(saved, target);
    }

    internal static bool CoversCheckpoint(BcrdtSnapshot saved, BcrdtSnapshot target)
    {
        if (!saved.StateVector.IsSupersetOf(target.StateVector)) return false;
        foreach (var (client, deletions) in target.DeleteSet.Clients)
        {
            if (!saved.DeleteSet.Clients.TryGetValue(client, out var persisted)) return false;
            var index = 0;
            foreach (var deletion in deletions)
            {
                while (index < persisted.Count && persisted[index].End <= deletion.Clock) index++;
                if (index >= persisted.Count || persisted[index].Clock > deletion.Clock || persisted[index].End < deletion.End)
                    return false;
            }
        }
        return true;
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
