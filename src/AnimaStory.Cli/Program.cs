using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AnimaStory;

Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

const string Usage = """
    AnimaStory command-line client

    show PROJECT                       Print Markdown and clip links as JSON.
    append PROJECT                     Append UTF-8 Markdown read from stdin.
    replace PROJECT EXACT_TEXT         Replace one exact match with UTF-8 stdin.
    link PROJECT EXACT_TEXT CLIP_NAME   Link one exact match to a clip name.
    mcp                                Serve desktop editor tools over MCP stdio.
    help                               Print this usage.

    Set ANIMASTORY_URL and ANIMASTORY_TOKEN in the environment.
    """;

if (args is ["mcp"])
{
    await DesktopMcp.RunAsync();
    return 0;
}

if (args.Length == 0 || args is ["help" or "--help" or "-h"])
{
    Console.WriteLine(Usage);
    return 0;
}

var command = args[0];
var valid = command switch
{
    "show" or "append" => args.Length == 2,
    "replace" => args.Length == 3,
    "link" => args.Length == 4,
    _ => false
};
if (!valid)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var address = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5087";
var token = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("Set ANIMASTORY_TOKEN before connecting.");
    return 2;
}

var id = args[1];
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
var cancellation = timeout.Token;
var beganMutation = false;
try
{
    var input = command is "append" or "replace" ? await Console.In.ReadToEndAsync(cancellation) : "";
    await using var connection = await ProjectConnection.OpenAsync(address, id, token, cancellation);
    await WaitUntilAsync(() => connection.Shared.IsSynced, cancellation);

    if (command != "show")
    {
        var actor = ProjectActor.Default with { Name = Environment.GetEnvironmentVariable("ANIMASTORY_EDITOR_NAME") ??
            ProjectActor.PlatformName + " CLI" };
        await connection.Session.SetActorAsync(actor, cancellation);
        var expected = await connection.Shared.Sync!.InvokeAsync(() =>
        {
            string? clipId = null;
            switch (command)
            {
                case "append":
                    connection.Project.Append(input);
                    break;
                case "replace":
                    connection.Project.ReplaceUnique(args[2], input);
                    break;
                case "link":
                    clipId = connection.Project.AttachUnique(args[2], args[3]);
                    break;
            }
            var source = connection.Shared.Crdt;
            return (Vector: source.GetStateVector(), Deletes: source.GetDeleteSet(), ClipId: clipId);
        }, cancellation);
        beganMutation = true;

        await using var observer = await ProjectConnection.OpenAsync(address, id, token, cancellation);
        while (!await observer.Shared.Sync!.InvokeAsync(() =>
        {
            if (!observer.Shared.IsSynced) return false;
            var target = observer.Shared.Crdt;
            if (!target.GetStateVector().IsSupersetOf(expected.Vector)) return false;
            var observed = target.GetDeleteSet().Clients;
            return expected.Deletes.Clients.All(pair => observed.TryGetValue(pair.Key, out var actual)
                && pair.Value.All(range => actual.Any(cover => cover.Clock <= range.Clock && cover.End >= range.End)));
        }, cancellation)) await Task.Delay(50, cancellation);
        await PrintAsync(observer, id, expected.ClipId, cancellation);
    }
    else
    {
        await PrintAsync(connection, id, null, cancellation);
    }

    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine(beganMutation
        ? "The operation was sent, but its result could not be verified. Run show before retrying."
        : "The connection or input timed out.");
    return 1;
}
catch (Exception error) when (error is HttpRequestException or ArgumentException or InvalidOperationException or IOException)
{
    Console.Error.WriteLine(beganMutation
        ? "The operation was sent, but its result could not be verified. Run show before retrying."
        : error.Message);
    return 1;
}

static async Task WaitUntilAsync(Func<bool> ready, CancellationToken cancellation)
{
    while (!ready()) await Task.Delay(50, cancellation);
}

static async Task PrintAsync(ProjectConnection connection, string project, string? clipId, CancellationToken cancellation)
{
    var snapshot = await connection.Shared.Sync!.InvokeAsync(() =>
        new { project, script = connection.Project.Script, clips = connection.Project.Clips(), clipId }, cancellation);
    Console.WriteLine(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    }));
}
