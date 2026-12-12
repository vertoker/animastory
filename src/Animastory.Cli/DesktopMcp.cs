using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Animastory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Server;

internal static class DesktopMcp
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task RunAsync()
    {
        var host = Host.CreateEmptyApplicationBuilder(settings: null);
        host.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = EditorApp.ProductName + " Desktop", Version = "1.0.0" };
        }).WithStdioServerTransport().WithTools<DesktopMcpTools>();
        await host.Build().RunAsync();
    }

    public static async Task<JsonElement> OpenAsync(string project, CancellationToken cancellation)
    {
        try { return await SendAsync(new("open", project), cancellation, connectionTimeoutMs: 500); }
        catch (TimeoutException)
        {
            var executable = Environment.GetEnvironmentVariable("ANIMASTORY_EDITOR_EXE");
            if (string.IsNullOrEmpty(executable)) executable = Path.Combine(AppContext.BaseDirectory, "Animastory.exe");
            if (!File.Exists(executable)) throw new McpException("Open Animastory or set ANIMASTORY_EDITOR_EXE to its executable.");
            var start = new ProcessStartInfo(Path.GetFullPath(executable));
            start.Environment["ANIMASTORY_PROJECT"] = project;
            using var process = Process.Start(start) ?? throw new McpException("The desktop editor did not start.");
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        startup.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            try { return await SendAsync(new("open", project), startup.Token, connectionTimeoutMs: 500); }
            catch (TimeoutException) { }
            catch (McpException error) when (error.Message.StartsWith("The editor is opening", StringComparison.Ordinal) ||
                                             error.Message.StartsWith("The editor is switching", StringComparison.Ordinal)) { }
            await Task.Delay(150, startup.Token);
        }
    }

    public static async Task<JsonElement> SendAsync(EditorCommand command, CancellationToken cancellation, int connectionTimeoutMs = 2500)
    {
        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        requestTimeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = requestTimeout.Token;
        using var pipe = new NamedPipeClientStream(".", EditorReply.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(connectionTimeoutMs, token); }
        catch (TimeoutException) when (command.Action != "open")
        {
            throw new McpException("Open the Animastory desktop editor with editor_open first.");
        }
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(command, Json).AsMemory(), token);
        var message = await reader.ReadLineAsync(token) ?? throw new McpException("The desktop editor closed the connection.");
        var reply = JsonSerializer.Deserialize<EditorReply>(message, Json)
            ?? throw new McpException("The desktop editor returned no result.");
        if (reply.Error is { } error) throw new McpException(error);
        return reply.Data is JsonElement data ? data : JsonSerializer.SerializeToElement(reply.Data, Json);
    }
}

[McpServerToolType]
internal sealed class DesktopMcpTools
{
    [McpServerTool(Name = "editor_open"), Description("Open a local Animastory project in the visible desktop editor. Starts the editor when needed.")]
    public static Task<JsonElement> Open(string project, CancellationToken cancellationToken) =>
        DesktopMcp.OpenAsync(project, cancellationToken);

    [McpServerTool(Name = "editor_state"), Description("Read the open project's script, media, tracks, clips and playhead from the live desktop editor.")]
    public static Task<JsonElement> State(CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("state"), cancellationToken);

    [McpServerTool(Name = "editor_link_server"), Description("Link the current project to the server configured in the editor.")]
    public static Task<JsonElement> LinkServer(string project, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("link_server", project), cancellationToken);

    [McpServerTool(Name = "editor_workspace"), Description("Show Media, Script, or Video in the desktop editor.")]
    public static Task<JsonElement> Workspace(string project, string section, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("workspace", project, section), cancellationToken);

    [McpServerTool(Name = "editor_append_script"), Description("Append UTF-8 Markdown to the live project and show its Script workspace.")]
    public static Task<JsonElement> Append(string project, string markdown, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("append", project, Text: markdown), cancellationToken);

    [McpServerTool(Name = "editor_replace_script"), Description("Replace one unique exact text match with the supplied Markdown.")]
    public static Task<JsonElement> Replace(string project, string exactText, string markdown, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("replace", project, exactText, markdown), cancellationToken);

    [McpServerTool(Name = "editor_link_clip"), Description("Link one unique exact script match to a clip name.")]
    public static Task<JsonElement> Link(string project, string exactText, string clipName, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("link", project, exactText, clipName), cancellationToken);

    [McpServerTool(Name = "editor_seek"), Description("Show the video workspace and seek the timeline to the specified millisecond.")]
    public static Task<JsonElement> Seek(string project, long timeMs, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("seek", project, TimeMs: timeMs), cancellationToken);

    [McpServerTool(Name = "editor_playback"), Description("Play or pause the preview in the visible editor.")]
    public static Task<JsonElement> Playback(string project, bool playing, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("playback", project, Playing: playing), cancellationToken);

    [McpServerTool(Name = "editor_add_track"), Description("Add a Video or Audio track to the current project.")]
    public static Task<JsonElement> AddTrack(string project, string kind, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("add_track", project, kind), cancellationToken);

    [McpServerTool(Name = "editor_import_media"), Description("Import a local video or audio file. Optionally select a track ID and a start time in milliseconds.")]
    public static Task<JsonElement> Import(string project, string absolutePath, CancellationToken cancellationToken,
        Guid? trackId = null, long? startMs = null) =>
        DesktopMcp.SendAsync(new("import", project, absolutePath, Track: trackId, TimeMs: startMs), cancellationToken);

    [McpServerTool(Name = "editor_place_media"), Description("Place an imported media asset at a free position on a compatible track.")]
    public static Task<JsonElement> Place(string project, string assetId, Guid trackId, long startMs, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("place", project, assetId, Track: trackId, TimeMs: startMs), cancellationToken);

    [McpServerTool(Name = "editor_move_clip"), Description("Move a clip to a compatible track and start time.")]
    public static Task<JsonElement> Move(string project, Guid clipId, Guid trackId, long startMs, CancellationToken cancellationToken) =>
        DesktopMcp.SendAsync(new("move", project, Track: trackId, TimeMs: startMs, Clip: clipId), cancellationToken);
}
