using System.IO.Pipes;
using System.Text.Json;
using Avalonia.Threading;

namespace Animastory;

internal sealed class DesktopEditorPipe : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly CancellationTokenSource stop = new();
    private readonly Task listener;

    public DesktopEditorPipe(EditorView editor) => listener = Task.Run(() => ServeAsync(editor, stop.Token));

    private static async Task ServeAsync(EditorView editor, CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(EditorReply.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellation);
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                requestTimeout.CancelAfter(TimeSpan.FromMinutes(2));
                try
                {
                    using var reader = new StreamReader(pipe, leaveOpen: true);
                    using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                    var message = await reader.ReadLineAsync(requestTimeout.Token);
                    if (message is null) continue;
                    EditorReply response;
                    try
                    {
                        var command = JsonSerializer.Deserialize<EditorCommand>(message, Json)
                            ?? throw new ArgumentException("The request is missing a command.");
                        var result = await Dispatcher.UIThread.InvokeAsync(
                            () => editor.RunAutomationAsync(command, requestTimeout.Token));
                        response = new EditorReply(result);
                    }
                    catch (OperationCanceledException) when (!requestTimeout.IsCancellationRequested)
                    {
                        response = new EditorReply(null, "The editor operation was cancelled.");
                    }
                    catch (Exception error) when (error is JsonException or ArgumentException or IOException or InvalidDataException or
                                                   InvalidOperationException or UnauthorizedAccessException)
                    {
                        response = new EditorReply(null, error.Message);
                    }
                    await writer.WriteLineAsync(JsonSerializer.Serialize(response, Json).AsMemory(), requestTimeout.Token);
                }
                catch (IOException) { }
                catch (OperationCanceledException) when (requestTimeout.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (IOException) { /* Another desktop instance owns the automation channel. */ }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await listener;
        stop.Dispose();
    }
}
