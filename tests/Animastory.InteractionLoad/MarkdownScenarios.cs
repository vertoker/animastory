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
    public static void ScriptTimelineFocus()
    {
        var id = "script-focus-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(AppData.Root, "workspaces", id);
        var opening = ProjectConnection.OpenLocalAsync(id, path);
        Harness.Wait(opening);
        var initial = opening.Result;
        var edit = initial.Timeline!.EditAsync(d =>
        {
            d.Append(new MediaAsset("missing.mp4", "Fixture", MediaKind.Video, 10000, false));
            return true;
        }).AsTask();
        Harness.Wait(edit);
        Harness.Wait(initial.DisposeAsync().AsTask());
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1280, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Click(window, script);
            window.KeyTextInput("abc");
            Harness.Pump();
            var timeline = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
            ClickAt(window, timeline, new Point(50, TimelineSurface.RulerHeight + 10));
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Harness.Pump();
            var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(read);
            var state = System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
            Harness.Check(state.GetProperty("playing").GetBoolean(), "Space on the visible timeline in Script must start playback.");
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Click(window, script);
            window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
            window.KeyTextInput(" ");
            Harness.Pump();
            Harness.Check(script.Text == "abc ", "Space in the script must insert a space, not control playback.");
            window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
            Harness.Pump();
            Harness.Check(script.Text == "abc", "Backspace in the script must edit text, not the timeline.");
            window.KeyPress(Key.Home, RawInputModifiers.Control, PhysicalKey.Home, null);
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Harness.Pump();
            Harness.Check(script.Text == "bc", "Delete in the script must delete text, not the selected clip.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == "abc", "Undo in the script must restore deleted text.");
            editor.DesktopShowSection("Media");
            Harness.Pump();
            ClickAt(window, timeline, new Point(50, TimelineSurface.RulerHeight + 10));
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Harness.Pump();
            read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(read);
            state = System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
            Harness.Check(state.GetProperty("playing").GetBoolean(), "Space on the visible timeline in Media must start playback.");
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            ClickAt(window, timeline, new Point(50, TimelineSurface.RulerHeight + 10));
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            var until = DateTime.UtcNow.AddSeconds(5);
            do
            {
                Harness.Pump();
                read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(read);
                state = System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
            } while (state.GetProperty("clips").GetArrayLength() > 0 && DateTime.UtcNow < until);
            Harness.Check(state.GetProperty("clips").GetArrayLength() == 0, "Delete on the focused timeline must remove the selected clip.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void Markdown()
    {
        var id = "markdown-input-" + Guid.NewGuid().ToString("N")[..8];
        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1280, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Harness.Check(!script.IsReadOnly, "Script must be editable after project opens.");
            Click(window, script);
            const string text = "Привет 世界 👩‍💻 café";
            foreach (var piece in new[] { "Привет ", "世界 ", "👩‍💻 ", "café" }) window.KeyTextInput(piece);
            Harness.Pump();
            Harness.Check(script.Text == text, "Unicode input must remain intact.");
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.SelectedText == text, "Ctrl+A must select the entire script.");
            var bold = editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Bold");
            Click(window, bold);
            Harness.Pump();
            Harness.Check(script.Text == "**" + text + "**", "Bold toolbar action must wrap the selected Unicode text.");
            Harness.Check(script.SelectedText == text, "Toolbar action must preserve the selection.");
            Harness.Check(script.IsKeyboardFocusWithin, "Bold toolbar action must return keyboard focus to the script.");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.Text == text, $"Undo must revert the formatting without losing text; actual: {script.Text}");
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
            Harness.Pump();
            Harness.Check(script.Text == "**" + text + "**", "Redo must restore formatting.");
            window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(script.IsReadOnly, "Reading mode must be read only.");
            window.KeyTextInput("unwanted");
            Harness.Pump();
            Harness.Check(script.Text == "**" + text + "**", "Reading mode must not edit text.");
            window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Check(!script.IsReadOnly, "Returning to Live Preview must restore editing.");
            window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
            window.KeyTextInput(" ✅");
            Harness.Pump();
            var expected = "**" + text + "** ✅";
            Harness.Check(script.Text == expected, "Typing after mode changes must preserve previous text.");
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Harness.Pump();
            Harness.Wait(editor.CloseProjectAsync());
            window.Close();
            editor = new EditorView(new FakeBackend());
            window = Harness.Show(editor, 1280, 800);
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Harness.Check(script.Text == expected, "Save and reopen must preserve the exact Unicode script.");
        }
        finally
        {
            Harness.Wait(editor.CloseProjectAsync());
            window.Close();
        }
    }

    private static void Click(Window window, Control target)
    {
        ClickAt(window, target, new Point(target.Bounds.Width / 2, target.Bounds.Height / 2));
    }

    private static void ClickAt(Window window, Control target, Point position)
    {
        var center = target.TranslatePoint(position, window)
            ?? throw new InvalidOperationException("Control is not attached to window.");
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Harness.Pump();
    }
}

