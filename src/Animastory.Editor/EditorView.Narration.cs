using Avalonia.Controls;

namespace Animastory;

public sealed partial class EditorView
{
    private Button? narrationButton;
    private bool narrationInProgress;

    private async Task NarrateSelectionAsync()
    {
        if (narrationButton is not { IsEnabled: true } button || switching || scriptDraftActive ||
            (scriptMode == ScriptMode.Source && !ScriptLinksMarkdown.Read(script.Text ?? "").Valid) ||
            connection is not { } source || binding is null) return;
        var selectedText = scriptMode == ScriptMode.Source
            ? ScriptLinksMarkdown.SelectedText(script.Text ?? "", script.SelectionStart, script.SelectionLength)
            : script.SelectedText;
        if (string.IsNullOrWhiteSpace(selectedText))
        {
            NotifyAction(EditorStrings.Get("Select text to narrate"));
            return;
        }
        var start = binding.ToDocumentIndex(ToPlainOffset(script.Text ?? "", script.SelectionStart));
        var length = binding.ToDocumentIndex(ToPlainOffset(script.Text ?? "", script.SelectionStart + script.SelectionLength)) - start;
        var original = source.Project.Script;
        narrationInProgress = true;
        button.IsEnabled = false;
        NotifyAction(EditorStrings.Get("Generating narration…"), busy: true);
        try
        {
            var clip = await timeline.NarrateAsync(selectedText);
            if (source != connection || switching) return;
            // The user can keep editing while the voice runs. Never anchor to stale offsets.
            if (length > 0 && start >= 0 && start + length <= original.Length && source.Project.Script == original)
            {
                source.Project.AttachClip(start, length, clip.Id, clip.Asset.Name);
                RefreshDocument();
            }
            NotifyAction(EditorStrings.Get("Narration added to timeline"));
        }
        catch (OperationCanceledException) { if (source == connection) actionNotice.IsVisible = false; }
        catch (Exception error)
        {
            if (source == connection) NotifyAction(EditorStrings.Format("Narration failed: {0}", error.Message), error: true);
        }
        finally { narrationInProgress = false; RefreshActions(); }
    }
}
