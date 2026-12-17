using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ScriptSearchNavigation()
    {
        const string content = "# Arrival\n\nOne quiet shadow.\n\n# Departure\n\nAnother quiet shadow.\n";
        foreach (var compact in new[] { false, true })
        {
            var id = compact ? "search-script-mobile" : "search-script-desktop";
            var seed = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
            Harness.Wait(seed);
            seed.Result.Project.Append(content);
            Harness.Wait(seed.Result.DisposeAsync().AsTask());
            var view = new EditorView(new FakeBackend(), compact: compact);
            var window = Harness.Show(view, compact ? 320 : 1240, compact ? 610 : 800);
            try
            {
                Harness.Wait(view.OpenFromProjectsAsync(id));
                view.DesktopShowSection("Script");
                Harness.Pump();
                var script = view.GetVisualDescendants().OfType<TextEditor>().Single();
                script.CaretOffset = 0;
                var icon = VisibleButton(view, "Find in script");
                var row = view.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "ScriptFindBar");
                var textTop = script.TranslatePoint(default, window)!.Value.Y;
                Activate(icon);
                var search = script.SearchPanel;
                Harness.Check(row.IsVisible && search.IsOpened, "The search button must open the script search.");
                var input = row.GetVisualDescendants().OfType<TextBox>().Single(text => text.IsEffectivelyVisible);
                var rowBottom = row.TranslatePoint(new Point(0, row.Bounds.Height), window)!.Value.Y;
                var openTextTop = script.TranslatePoint(default, window)!.Value.Y;
                Harness.Check(rowBottom <= openTextTop && openTextTop > textTop,
                    "Opening Find must add a row above the script without covering its text.");
                Harness.Check(input.IsFocused, "Pressing Find must let the user type immediately.");
                Harness.Wait(window.Clipboard!.SetTextAsync("quiet shadow"));
                window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
                Harness.RunFor(60);
                Harness.Check(script.SelectionStart == content.IndexOf("quiet shadow", StringComparison.Ordinal) &&
                    script.SelectedText == "quiet shadow", $"Pasting into search must select the first matching phrase. Compact={compact}, " +
                    $"value '{input.Text}', pattern '{search.SearchPattern}', selection {script.SelectionStart} '{script.SelectedText}'.");
                SaveWorkspaceFrame(window, compact ? "script-find-320" : "script-find-desktop");

                if (compact) Activate(FindButton("Next match"));
                else window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Harness.Pump();
                Harness.Check(script.SelectionStart == content.LastIndexOf("quiet shadow", StringComparison.Ordinal) && input.IsFocused,
                    "Navigating must reveal the next occurrence and preserve query focus.");
                Activate(FindButton("Previous match"));
                Harness.Check(script.SelectionStart == content.IndexOf("quiet shadow", StringComparison.Ordinal),
                    "Previous match must return to the original occurrence.");
                Activate(FindButton("Close"));
                CheckClosed("The close button");
                if (compact) Harness.Check(!script.IsKeyboardFocusWithin,
                    "Closing phone search must return focus outside the script input.");

                Activate(icon);
                Activate(icon);
                CheckClosed("Pressing the Find icon twice");

                script.TextArea.Focus();
                window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
                Harness.RunFor(50);
                Harness.Check(row.IsVisible && input.IsFocused, "Ctrl+F must open and focus the same inline bar.");
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Harness.RunFor(50);
                CheckClosed("Escape");

                Button FindButton(string action) => row.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.IsEffectivelyVisible && AutomationProperties.GetName(button) == action);

                void Activate(Button control)
                {
                    if (compact)
                    {
                        var at = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
                        using var touch = window.TouchBegin(at, RawInputModifiers.None);
                        window.TouchEnd(touch, at, RawInputModifiers.None);
                    }
                    else Click(window, control);
                    Harness.RunFor(70);
                }

                void CheckClosed(string action)
                {
                    Harness.Check(!search.IsOpened && !row.IsVisible && script.Text == content && !view.CanUndoEdit,
                        $"{action} must close Find and leave the script and project history intact.");
                    Harness.Check(Math.Abs(script.TranslatePoint(default, window)!.Value.Y - textTop) < 1,
                        $"{action} must return the row's space to the script.");
                }
            }
            finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
        }
    }
}
