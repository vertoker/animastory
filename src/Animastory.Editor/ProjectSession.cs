using System.Text.Json;
using Bit.Bcrdt;

namespace Animastory;

public sealed record ProjectActor(string Id, string Name, string Device)
{
    public static string PlatformName => OperatingSystem.IsAndroid() ? "Android" : OperatingSystem.IsWindows() ? "Windows" :
        OperatingSystem.IsMacOS() ? "macOS" : "Linux";

    public static ProjectActor Default { get; } = new(Guid.NewGuid().ToString("N"),
        Environment.GetEnvironmentVariable("ANIMASTORY_EDITOR_NAME") ?? PlatformName, PlatformName);
}

public sealed record ProjectAction(Guid Id, DateTimeOffset Time, ProjectActor Actor, string Action, string? Detail, string? ParentIds = null)
{
    public override string ToString() => $"{Action} · {Actor.Name}";
}
public sealed record ProjectParticipant(ulong Id, string ProfileId, string Name, string Device, string? Activity, bool IsLocal);

public sealed class ProjectSession : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly BcrdtCollaborativeDocument document;
    private readonly BcrdtMap history;
    private readonly BcrdtMap roster;
    private readonly IDisposable historyObserver;
    private readonly IDisposable rosterObserver;
    private readonly Dictionary<string, ProjectAction> actionIndex = new(StringComparer.Ordinal);
    private volatile ProjectAction[] actions;
    private string headIds;
    private volatile ProjectParticipant[] participants = [];
    private volatile ProjectActor[] knownParticipants = [];
    private volatile ProjectActor actor = ProjectActor.Default;
    private string? activity;

    private ProjectSession(BcrdtCollaborativeDocument document)
    {
        this.document = document;
        history = document.Crdt.GetMap("action-history-v1");
        roster = document.Crdt.GetMap("participant-roster-v1");
        foreach (var (key, value) in history) UpdateAction(key, value);
        actions = OrderedActions();
        headIds = HistoryGraph.Heads(actions);
        historyObserver = history.Observe((change, _) =>
        {
            foreach (var key in change.Keys.Keys) UpdateAction(key, history.Get(key));
            actions = OrderedActions();
            headIds = HistoryGraph.Heads(actions);
            ReadRoster();
        });
        rosterObserver = roster.Observe((_, _) => ReadRoster());
        document.Presence.Changed += CaptureParticipants;
        ReadRoster();
        CaptureParticipants();
    }

    public event Action? Changed;
    public IReadOnlyList<ProjectAction> Actions => actions;
    public IReadOnlyList<ProjectParticipant> Participants => participants;
    public IReadOnlyList<ProjectActor> KnownParticipants => knownParticipants;
    public ProjectActor LocalActor => actor;

    internal static ValueTask<ProjectSession> OpenAsync(BcrdtCollaborativeDocument document, CancellationToken cancel) =>
        InvokeAsync(document, () => new ProjectSession(document), cancel);

    public async ValueTask SetActorAsync(ProjectActor value, CancellationToken cancel = default) =>
        await InvokeAsync(document, () =>
        {
            actor = new ProjectActor(Limit(value.Id, 80) ?? ProjectActor.Default.Id,
                Limit(value.Name, 60) ?? ProjectActor.PlatformName, Limit(value.Device, 40) ?? ProjectActor.PlatformName);
            PublishActor();
            return true;
        }, cancel);

    public async ValueTask SetActivityAsync(string value) => await InvokeAsync(document, () =>
    {
        if (document.Sync is not null && activity != value)
        {
            activity = value;
            document.Presence.SetActivity(value);
        }
        return true;
    }, CancellationToken.None);

    // Called with the document on its owning context or inside the sync provider's gate.
    internal void Record(string action, string? detail = null)
    {
        var entry = new ProjectAction(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, action, Limit(detail, 180), headIds);
        history.Set(entry.Id.ToString("N"), JsonSerializer.Serialize(entry, Json));
    }

    private void PublishActor()
    {
        if (document.Sync is null) return;
        var saved = JsonSerializer.Serialize(actor, Json);
        if (roster.Get(actor.Id) as string != saved) roster.Set(actor.Id, saved);
        document.Presence.SetUser(new BcrdtCollaboratorInfo(actor.Id, actor.Name, BcrdtPresenceService.SuggestColor(actor.Id), null));
        document.Presence.SetCustomField("device", actor.Device);
        CaptureParticipants();
    }

    private void CaptureParticipants()
    {
        if (document.Sync is null) return;
        participants = document.Presence.Participants.Where(person => person.User is not null)
            .Select(person => new ProjectParticipant(person.ClientId, Limit(person.User!.Id, 80) ?? $"session-{person.ClientId}", Limit(person.User.Name, 60) ?? "Collaborator",
                Limit(person.Custom?.GetValueOrDefault("device") as string, 40) ?? "Device", Limit(person.Activity, 60), person.IsLocal))
            .OrderByDescending(person => person.IsLocal).ThenBy(person => person.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Changed?.Invoke();
    }

    private void ReadRoster()
    {
        var known = new Dictionary<string, ProjectActor>(StringComparer.Ordinal);
        foreach (var (id, value) in roster)
        {
            if (value is not string { Length: <= 2048 } json) continue;
            try
            {
                if (JsonSerializer.Deserialize<ProjectActor>(json, Json) is { } member && member.Id == id && Limit(id, 80) == id)
                    known[id] = new ProjectActor(id, Limit(member.Name, 60) ?? "Collaborator", Limit(member.Device, 40) ?? "Device");
            }
            catch (JsonException) { }
        }
        foreach (var action in actions)
            if (Limit(action.Actor.Id, 80) is { } id) known.TryAdd(id, action.Actor with { Id = id });
        knownParticipants = known.Values.OrderBy(member => member.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(member => member.Id, StringComparer.Ordinal).ToArray();
        Changed?.Invoke();
    }

    private void UpdateAction(string key, object? value)
    {
        actionIndex.Remove(key);
        if (value is not string { Length: <= 4096 } json || !Guid.TryParseExact(key, "N", out var id)) return;
        try
        {
            var action = JsonSerializer.Deserialize<ProjectAction>(json, Json);
            if (action is { Actor: not null } && action.Id == id && Limit(action.Action, 80) is { } label)
                actionIndex[key] = action with
                {
                    Action = label, Detail = Limit(action.Detail, 180),
                    Actor = action.Actor with { Name = Limit(action.Actor.Name, 60) ?? "Collaborator", Device = Limit(action.Actor.Device, 40) ?? "Device" }
                };
        }
        catch (JsonException) { }
    }

    private ProjectAction[] OrderedActions() => actionIndex.Values.OrderByDescending(entry => entry.Time).ThenBy(entry => entry.Id).ToArray();

    private static string? Limit(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null :
        string.Concat(value.Trim().EnumerateRunes().Take(length));

    private static ValueTask<T> InvokeAsync<T>(BcrdtCollaborativeDocument document, Func<T> operation, CancellationToken cancel)
    {
        if (document.Sync is { } sync) return sync.InvokeAsync(operation, cancel);
        cancel.ThrowIfCancellationRequested();
        return ValueTask.FromResult(operation());
    }

    public async ValueTask DisposeAsync() => await InvokeAsync(document, () =>
    {
        document.Presence.Changed -= CaptureParticipants;
        historyObserver.Dispose();
        rosterObserver.Dispose();
        return true;
    }, CancellationToken.None);
}
