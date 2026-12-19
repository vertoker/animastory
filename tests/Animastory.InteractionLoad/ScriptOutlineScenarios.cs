using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ScriptOutlineNavigation()
    {
        var content = "# **Opening** &amp; rain\n\n```md\n# A sample heading\n```\n\n" +
            string.Join("\n\n", Enumerable.Range(1, 50).Select(i => $"## Scene {i:D2}\n\nBeat {i} of the animatic.")) +
            "\n\nLast scene\n----------\n\nA quiet station.\n";
        foreach (var compact in new[] { false, true })
        {
            var id = compact ? "outline-mobile" : "outline-desktop";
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
                var outline = VisibleButton(view, "Script outline");
                if (compact)
                {
                    var at = outline.TranslatePoint(new Rect(outline.Bounds.Size).Center, window)!.Value;
                    using var touch = window.TouchBegin(at, RawInputModifiers.None);
                    window.TouchEnd(touch, at, RawInputModifiers.None);
                }
                else Click(window, outline);
                Harness.RunFor(120);
                var popup = window.OpenedPopups.Single();
                var list = popup.Child!.GetVisualDescendants().OfType<ListBox>().Single();
                var entries = list.Items.OfType<MarkdownView.Heading>().ToArray();
                Harness.Check(entries.Length == 52 && entries[0].Text == "Opening & rain" &&
                    entries[1].Level == 2 && entries[^1].Text == "Last scene",
                    "The outline must parse visible Markdown headings at all levels and exclude fenced examples.");
                list.ScrollIntoView(entries[^1]);
                Harness.RunFor(90);
                var row = list.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Last scene");
                var root = TopLevel.GetTopLevel(row)!;
                var center = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), root)!.Value;
                if (compact)
                {
                    using var touch = root.TouchBegin(center, RawInputModifiers.None);
                    root.TouchEnd(touch, center, RawInputModifiers.None);
                }
                else
                {
                    root.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                    root.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                }
                Harness.RunFor(100);
                Harness.Check(!popup.IsOpen && script.CaretOffset == content.IndexOf("Last scene", StringComparison.Ordinal) &&
                    script.VerticalOffset > 0 && script.Text == content && !view.CanUndoEdit,
                    $"Selecting a distant scene must reveal it and move only the caret. Compact {compact}, " +
                    $"popup {popup.IsOpen}, caret {script.CaretOffset}, scroll {script.VerticalOffset}, undo {view.CanUndoEdit}.");
                if (compact) Harness.Check(!script.IsKeyboardFocusWithin,
                    "A touch jump must leave the script ready to read without opening an input method.");
            }
            finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
        }
    }
}
