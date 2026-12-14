using Animastory;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ScriptCompositeHistory()
    {
        var first = "history-a-" + Guid.NewGuid().ToString("N")[..8];
        var second = "history-b-" + Guid.NewGuid().ToString("N")[..8];
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1280, 800);
        window.Activate();
        Harness.Pump();
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Click(window, script);
            const string original = "one 🧑‍🚀";
            const string replacement = "привет 🐈";
            window.KeyTextInput(original);
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Click(window, editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Bold"));
            Harness.Check(script.Text == "**" + original + "**" && script.SelectedText == original, "Bold must preserve Unicode selection.");
            window.KeyTextInput(replacement);
            Harness.Pump();
            Harness.Check(script.Text == "**" + replacement + "**", "Typing must replace just the selected Unicode text.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "**" + original + "**", "Undo must restore the replaced Unicode selection.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == original, "Second undo must restore the original plain text.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Pump();
            Harness.Check(script.Text == "**" + replacement + "**", "Redo must restore formatting and replacement in order.");
            foreach (var section in new[] { "Media", "Export", "Script" }) Click(window, VisibleButton(editor, section));
            Click(window, script);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "**" + original + "**", "Switching workspaces must retain the current project's undo history.");
            window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
            window.KeyTextInput(" + résumé");
            Harness.Pump();
            var firstExpected = "**" + original + "** + résumé";
            Harness.Check(script.Text == firstExpected, "Typing after undo must create a new edit without losing Unicode.");
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Harness.Pump();
            // Create the second workspace first, then open it through its real project card.
            var open = ProjectConnection.OpenLocalAsync(second, Path.Combine(AppData.Root, "workspaces", second));
            Harness.Wait(open);
            Harness.Wait(open.Result.DisposeAsync().AsTask());
            OpenWorkspaceThroughProjects(window, editor, second);
            Harness.Pump();
            Harness.Check(script.IsKeyboardFocusWithin, $"Opening a project in Script must restore focus for immediate typing (window active: {window.IsActive}).");
            Harness.Check(script.Text == "", "Second project must start with an empty script.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "", "Undo must not pull the first project's history into the second.");
            window.KeyTextInput("第二 проект");
            Harness.Pump();
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "", "Undo in the second project must affect only its own text.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Pump();
            Harness.Check(script.Text == "第二 проект", "Redo must restore the second project's text.");
            for (var index = 0; index < 12; index++)
            {
                window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
                window.KeyTextInput($"Revision {index:00} 世界");
            }
            Harness.Pump();
            for (var index = 0; index < 12; index++) window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "第二 проект", "Twelve undo actions must restore the second project's earlier revision.");
            for (var index = 0; index < 12; index++) window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Pump();
            Harness.Check(script.Text == "Revision 11 世界", "Twelve redo actions must restore the latest revision.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            window.KeyTextInput("new branch");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Pump();
            Harness.Check(script.Text == "new branch", "A new edit after undo must discard obsolete redo actions.");
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            Click(window, script);
            Harness.Check(script.Text == firstExpected, "Returning to the first project must preserve its own text.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == firstExpected, "A reopened project must not retain another project's undo stack.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }
}
