using Animastory;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ProjectOpenDoesNotActivateInactiveWindow()
    {
        var first = "inactive-a-" + Guid.NewGuid().ToString("N")[..8];
        var second = "inactive-b-" + Guid.NewGuid().ToString("N")[..8];
        var created = ProjectConnection.OpenLocalAsync(second, Path.Combine(AppData.Root, "workspaces", second));
        Harness.Wait(created);
        Harness.Wait(created.Result.DisposeAsync().AsTask());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new EditorView(new FakeBackend(), AppSettings.Load(), openLocalProject: async (id, path, cancellation) =>
        {
            if (id == second)
            {
                entered.TrySetResult();
                await resume.Task.WaitAsync(cancellation);
            }
            return await ProjectConnection.OpenLocalAsync(id, path, cancellation);
        });
        var window = Harness.Show(editor, 1280, 800);
        window.Activate();
        Window? other = null;
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            Click(window, VisibleButton(editor, "Projects"));
            Click(window, ProjectCardInView(window, editor, second));
            Harness.Wait(entered.Task);
            window.Hide();
            other = Harness.Show(new Border(), 200, 150);
            other.Activate();
            Harness.Pump();
            Harness.Check(other.IsActive && !window.IsActive, "Other headless window must be active before completion.");
            resume.TrySetResult();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (editor.IsOpeningProject && DateTime.UtcNow < until) { Harness.Pump(); Thread.Sleep(2); }
            Harness.Check(!editor.IsOpeningProject, "Delayed opening did not finish.");
            Harness.Check(other.IsActive && !window.IsActive, "Completing a project open must not activate another window.");
            Harness.Check(!editor.GetVisualDescendants().OfType<TextEditor>().Single().IsKeyboardFocusWithin,
                "An inactive editor must not seize keyboard focus when opening finishes.");
        }
        finally
        {
            resume.TrySetResult();
            if (other is not null) other.Close();
            Harness.Wait(editor.CloseProjectAsync());
            window.Close();
        }
    }
}
