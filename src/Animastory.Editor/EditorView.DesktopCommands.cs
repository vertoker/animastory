using Avalonia.VisualTree;

namespace Animastory;

public sealed partial class EditorView
{
    public bool DesktopHasProject => HasOpenProject;
    public Avalonia.Controls.Button DesktopSettingsButton => toolbar.Settings;
    public bool DesktopCanOpenProject => !IsOpeningProject;
    public bool DesktopCanEditScript => HasOpenProject && workspaceRoot.IsVisible && settingsScreen?.IsVisible != true && section == WorkspaceSection.Script && !script.IsReadOnly;
    private void RestoreWorkspaceFocus()
    {
        if (!workspaceRoot.IsVisible || !HasOpenProject) return;
        if (section == WorkspaceSection.Script && !script.IsReadOnly) script.TextArea.Focus();
        else this.GetVisualDescendants().OfType<TimelineSurface>().FirstOrDefault(surface => surface.IsEffectivelyVisible)?.Focus();
    }
    public Task DesktopShowProjectsAsync() { CloseSettings(); return ShowProjectsAsync(); }
    public void DesktopShowSettings() => ShowSettings();
    public Task DesktopSaveToFolderAsync() => SaveToFolderAsync();
    public async Task DesktopOpenFolderAsync()
    {
        if (IsOpeningProject) return;
        CloseSettings();
        await ShowProjectsAsync();
        try { await PickExistingProjectAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { projects.Refresh(error.Message); }
    }
    public void DesktopUndo() { if (DesktopCanEditScript) { script.Undo(); script.TextArea.Focus(); } }
    public void DesktopRedo() { if (DesktopCanEditScript) { script.Redo(); script.TextArea.Focus(); } }
    public void DesktopSelectAll() { if (DesktopCanEditScript) { script.SelectAll(); script.TextArea.Focus(); } }
    public void DesktopShowSection(string name)
    {
        if (!HasOpenProject || !Enum.TryParse<WorkspaceSection>(name, out var selected)) return;
        CloseSettings();
        CloseProjects();
        SelectWorkspace(selected);
    }
}
