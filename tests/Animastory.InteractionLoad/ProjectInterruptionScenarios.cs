using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void InterruptedProjectOpening()
    {
        var first = "interrupt-a-" + Guid.NewGuid().ToString("N")[..8];
        var second = "interrupt-b-" + Guid.NewGuid().ToString("N")[..8];
        var delayOpen = true;
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new EditorView(new FakeBackend(), AppSettings.Load(), openLocalProject: async (id, path, cancellation) =>
        {
            if (id == second && delayOpen)
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellation);
            }
            return await ProjectConnection.OpenLocalAsync(id, path, cancellation);
        });
        var window = Harness.Show(editor, 1280, 800);
        window.Activate();
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Click(window, script);
            window.KeyTextInput("Несохранённый 🌿");
            var expectedText = "Несохранённый 🌿";
            Harness.Pump();
            for (var iteration = 0; iteration < 10; iteration++)
            {
                var pending = editor.OpenFromProjectsAsync(second);
                Harness.Check(editor.IsOpeningProject, "Opening must expose its cancellation state immediately.");
                Harness.Wait(entered.Task);
                var competing = editor.OpenFromProjectsAsync(second);
                try { Harness.Wait(competing); throw new InvalidOperationException("Concurrent opening should be rejected."); }
                catch (OperationCanceledException) { }
                Harness.Check(editor.IsOpeningProject, "Rejecting a duplicate must not cancel the original open.");
                window.KeyTextInput("+");
                expectedText += "+";
                Harness.Check(script.Text == expectedText, "The current script must remain editable while a new project loads.");
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                var cancel = editor.GetVisualDescendants().OfType<Button>().First(button =>
                    button.IsEffectivelyVisible && Equals(ToolTip.GetTip(button), "Cancel"));
                Click(window, cancel);
                try { Harness.Wait(pending); throw new InvalidOperationException("Opening should have been cancelled."); }
                catch (OperationCanceledException) { }
                Harness.Check(!editor.IsOpeningProject && editor.DesktopCanEditScript, "Cancellation must restore the current editor.");
                Harness.Check(script.Text == expectedText, "Cancellation must preserve unsaved text.");
                Harness.Check(script.IsKeyboardFocusWithin, "Cancelling an open must restore script keyboard focus.");
                window.KeyTextInput("?");
                window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                Harness.Check(script.Text == expectedText, "Typing and Undo must work immediately after cancellation.");
                entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            delayOpen = false;
            var lockTask = ProjectConnection.OpenLocalAsync(second, Path.Combine(AppData.Root, "workspaces", second));
            Harness.Wait(lockTask);
            var locked = lockTask.Result;
            try
            {
                Click(window, VisibleButton(editor, "Projects"));
                Click(window, ProjectCardInView(window, editor, second));
                var until = DateTime.UtcNow.AddSeconds(5);
                while (editor.IsOpeningProject && DateTime.UtcNow < until) { Harness.Pump(); Thread.Sleep(2); }
                Harness.Pump();
                Harness.Check(!editor.IsOpeningProject && !editor.DesktopCanEditScript, "A failed open must leave the Projects screen available.");
                Harness.Check(editor.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible &&
                    AutomationProperties.GetName(block) == "Project feedback" && !string.IsNullOrWhiteSpace(block.Text)),
                    "The failed open must display its error.");
                Harness.Check(editor.GetVisualDescendants().OfType<ProjectsView>().Single().IsKeyboardFocusWithin,
                    $"Projects must retain keyboard focus after failure; actual: {window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "null"}.");
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Harness.Pump();
                Harness.Check(editor.DesktopCanEditScript && script.IsKeyboardFocusWithin, "Escape after a failed open must restore the previous script focus.");
                Harness.Check(script.Text == expectedText, "A failed open must preserve the previous project text.");
            }
            finally { Harness.Wait(locked.DisposeAsync().AsTask()); }
            window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
            window.KeyTextInput(" + продолжение");
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Harness.Pump();
            var expected = expectedText + " + продолжение";
            Harness.Check(script.Text == expected, "The editor must accept typing after a failed open.");
            Harness.Wait(editor.OpenFromProjectsAsync(second));
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            Harness.Check(script.Text == expected, "Switching away and back must retain text entered after failure.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }
}
