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
    help                               Print this usage.

    Set ANIMASTORY_URL and ANIMASTORY_TOKEN in the environment.
    """;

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

    string? clipId = null;
    if (command != "show")
    {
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
        beganMutation = true;

        var source = connection.Shared.Crdt;
        var expected = source.Transact(_ => (Vector: source.GetStateVector(), Deletes: source.GetDeleteSet()));
        await using var observer = await ProjectConnection.OpenAsync(address, id, token, cancellation);
        await WaitUntilAsync(() =>
        {
            if (!observer.Shared.IsSynced) return false;
            var target = observer.Shared.Crdt;
            return target.Transact(_ =>
            {
                if (!target.GetStateVector().IsSupersetOf(expected.Vector)) return false;
                var observed = target.GetDeleteSet().Clients;
                return expected.Deletes.Clients.All(pair => observed.TryGetValue(pair.Key, out var actual)
                    && pair.Value.All(range => actual.Any(cover => cover.Clock <= range.Clock && cover.End >= range.End)));
            });
        }, cancellation);
        Print(observer, id, clipId);
    }
    else
    {
        Print(connection, id, null);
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

static void Print(ProjectConnection connection, string project, string? clipId)
{
    var snapshot = connection.Shared.Crdt.Transact(_ =>
        new { project, script = connection.Project.Script, clips = connection.Project.Clips(), clipId });
    Console.WriteLine(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    }));
}
