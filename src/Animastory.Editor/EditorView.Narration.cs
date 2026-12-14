using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

public sealed partial class EditorView
{
    private Button? narrationButton;
    private readonly TextBlock narrationStatus = new() { VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, MaxWidth = 350, FontSize = 11, Foreground = EditorTheme.Muted };

    private async Task NarrateSelectionAsync()
    {
        if (narrationButton is not { IsEnabled: true } button || !HasOpenProject) return;
        var selectedText = script.SelectedText;
        if (string.IsNullOrWhiteSpace(selectedText))
        {
            narrationStatus.Text = EditorStrings.Get("Select text to narrate");
            return;
        }
        button.IsEnabled = false;
        narrationStatus.Text = EditorStrings.Get("Generating narration…");
        try
        {
            await timeline.NarrateAsync(selectedText);
            narrationStatus.Text = EditorStrings.Get("Narration added to timeline");
        }
        catch (OperationCanceledException) { narrationStatus.Text = ""; }
        catch (Exception error)
        {
            narrationStatus.Text = EditorStrings.Format("Narration failed: {0}", error.Message);
        }
        finally { button.IsEnabled = true; }
    }
}
