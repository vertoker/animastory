using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ScriptFormattingToolbar()
    {
        const string original = "Opening shot";
        foreach (var (width, compact) in new[] { (280, true), (320, true), (1240, false) })
        {
            var id = $"script-format-{width}";
            var seed = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
            Harness.Wait(seed);
            seed.Result.Project.Append(original);
            Harness.Wait(seed.Result.DisposeAsync().AsTask());
            var view = new EditorView(new FakeBackend(), compact: compact);
            var window = Harness.Show(view, width, compact ? 610 : 800);
            try
            {
                Harness.Wait(view.OpenFromProjectsAsync(id));
                view.DesktopShowSection("Script");
                Harness.Pump();
                var script = view.GetVisualDescendants().OfType<TextEditor>().Single();
                var bold = VisibleButton(view, "Bold");
                var italic = VisibleButton(view, "Italic");
                var highlight = VisibleButton(view, "Highlight");
                var tools = bold.FindAncestorOfType<ScrollViewer>()!;
                SaveWorkspaceFrame(window, $"script-format-{width}");
                Harness.Check(InsideToolbar(bold) && InsideToolbar(italic) && (width == 280 || InsideToolbar(highlight)),
                    $"The primary formatting tools must fit without scrolling at {width}px. Viewport {tools.Bounds}. " +
                    $"Local positions: {bold.TranslatePoint(default, tools)}, {italic.TranslatePoint(default, tools)}, {highlight.TranslatePoint(default, tools)}.");

                script.Select(0, "Opening".Length);
                Activate(bold);
                Harness.Check(script.Text == "**Opening** shot" && script.SelectedText == "Opening",
                    "Formatting must apply to the selected word and keep the selection.");
                Activate(italic);
                Harness.Check(script.Text == "***Opening*** shot", "Italic must stay reachable after using Bold.");
                window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                Harness.RunFor(65);
                Harness.Check(script.Text == original, "Undo must reverse both toolbar edits.");

                var find = VisibleButton(view, "Find in script");
                var link = VisibleButton(view, "Link clip to script");
                var expand = VisibleButton(view, "Expand panel");
                var fixedPositions = new[] { find, link, expand }.Select(Center).ToArray();
                if (compact)
                {
                    var start = tools.TranslatePoint(new Point(tools.Bounds.Width - 10, 20), window)!.Value;
                    var end = tools.TranslatePoint(new Point(8, 20), window)!.Value;
                    for (var i = 0; i < 2; i++)
                    {
                        using var touch = window.TouchBegin(start, RawInputModifiers.None);
                        window.TouchMove(touch, start + (end - start) * .55, RawInputModifiers.None);
                        window.TouchMove(touch, end, RawInputModifiers.None);
                        window.TouchEnd(touch, end, RawInputModifiers.None);
                        Harness.RunFor(200);
                    }
                    Harness.Check(new[] { find, link, expand }.Select(Center).SequenceEqual(fixedPositions),
                        "Find, link, and expand must stay in place when swiping through phone tools.");
                }
                else
                {
                    window.MouseWheel(Center(bold), new Vector(0, -4));
                    Harness.RunFor(70);
                }
                Harness.Check(tools.Offset.X > 0 &&
                    Center(VisibleButton(view, "Code block")).X < Center(VisibleButton(view, "Expand panel")).X,
                    "Additional Markdown tools must be reachable by scrolling.");

                bool InsideToolbar(Control control)
                {
                    var origin = control.TranslatePoint(default, tools)!.Value;
                    return origin.X >= 0 && origin.X + control.Bounds.Width <= tools.Bounds.Width;
                }

                Point Center(Control control) => control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;

                void Activate(Button control)
                {
                    if (compact)
                    {
                        var at = Center(control);
                        using var touch = window.TouchBegin(at, RawInputModifiers.None);
                        window.TouchEnd(touch, at, RawInputModifiers.None);
                    }
                    else Click(window, control);
                    Harness.RunFor(50);
                }
            }
            finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
        }
    }
}
