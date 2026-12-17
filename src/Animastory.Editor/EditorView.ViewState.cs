using System.Text.Json;
using Avalonia.Threading;

namespace Animastory;

public sealed partial class EditorView
{
    private const string ViewStateFile = ".editor-view.json";
    private sealed record ProjectViewState(string Section, long PositionMs, int ScriptCaret);

    private void RememberProjectView()
    {
        if (connection is null || currentId is not { } id) return;
        var path = Path.Combine(WorkspaceRoot, id, ViewStateFile);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var state = new ProjectViewState(section.ToString(), timeline.Position,
            ToPlainOffset(script.Text ?? "", script.CaretOffset));
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(state));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    private bool RestoreProjectView(string id)
    {
        ProjectViewState? state;
        try
        {
            var path = Path.Combine(WorkspaceRoot, id, ViewStateFile);
            if (!File.Exists(path)) return false;
            state = JsonSerializer.Deserialize<ProjectViewState>(File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
        if (state is null || !Enum.TryParse<WorkspaceSection>(state.Section, out var lastSection) || !Enum.IsDefined(lastSection))
            return false;

        SelectWorkspace(compact && lastSection == WorkspaceSection.Export ? WorkspaceSection.Video : lastSection);
        if (state.PositionMs != 0) timeline.RestorePosition(state.PositionMs);
        var contents = script.Text ?? "";
        var offset = scriptMode == ScriptMode.Source ? ScriptLinksMarkdown.SourceOffset(ScriptLinksMarkdown.Read(contents), state.ScriptCaret)
            : Math.Clamp(state.ScriptCaret, 0, contents.Length);
        script.CaretOffset = offset;
        Dispatcher.UIThread.Post(() =>
        {
            if (currentId != id || section != WorkspaceSection.Script || script.CaretOffset != offset) return;
            var location = script.Document.GetLocation(offset);
            script.ScrollTo(location.Line, location.Column);
        }, DispatcherPriority.Loaded);
        return true;
    }
}
