using Animastory;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ScriptFormattingToolbar()
    {
        const string original = "# Scene\n\nOpening shot";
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
                var outline = VisibleButton(view, "Script outline");
                var find = VisibleButton(view, "Find in script");
                var link = VisibleButton(view, "Link clip to script");
                var expand = VisibleButton(view, "Expand panel");
                var tools = highlight.FindAncestorOfType<ScrollViewer>()!;
                var rail = view.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Name == "ScriptToolsScrollBar");
                var fixedButtons = new[] { outline, find, bold, italic, expand };
                var fixedPositions = fixedButtons.Select(Center).ToArray();
                SaveWorkspaceFrame(window, $"script-format-{width}");
                Harness.Check(fixedButtons.All(button => button.FindAncestorOfType<ScrollViewer>() != tools &&
                    Center(button).X >= button.Bounds.Width / 2 && Center(button).X + button.Bounds.Width / 2 <= width),
                    $"Outline, Find, Bold, Italic, and Expand must be fully visible without scrolling at {width}px.");
                Harness.Check(!compact || InsideToolbar(link), "Linking a clip must be accessible at the beginning of the phone toolbar.");
                Harness.Check(rail.IsEffectivelyVisible && rail.Bounds.Height >= 10 &&
                    rail.Bounds.Width > tools.Bounds.Width && rail.Maximum > 0,
                    "Overflow must have a separate, persistent, wide scroll track.");
                var railLeft = rail.TranslatePoint(default, window)!.Value.X;
                Harness.Check(!compact || railLeft >= 24 && railLeft + rail.Bounds.Width <= width - 24,
                    "The phone rail must stay outside the system back gesture area on both edges.");

                var thumb = rail.GetVisualDescendants().OfType<Thumb>().Single();
                var pagePoint = rail.TranslatePoint(new Point((thumb.Bounds.Width + rail.Bounds.Width) / 2, rail.Bounds.Height / 2), window)!.Value;
                if (compact)
                {
                    using var touch = window.TouchBegin(pagePoint, RawInputModifiers.None);
                    window.TouchEnd(touch, pagePoint, RawInputModifiers.None);
                }
                else Click(window, pagePoint);
                Harness.RunFor(150);
                Harness.Check(tools.Offset.X > 0 && Math.Abs(rail.Value - tools.Offset.X) < 1,
                    $"Tapping or clicking the track must advance the toolbar. Width={width}, value={rail.Value}, offset={tools.Offset.X}.");

                var thumbStart = Center(thumb);
                var thumbEnd = rail.TranslatePoint(new Point(rail.Bounds.Width - 8, rail.Bounds.Height / 2), window)!.Value;
                Drag(thumbStart, thumbEnd);
                Harness.Check(tools.Offset.X > rail.Maximum / 2 && Math.Abs(rail.Value - tools.Offset.X) < 1,
                    "Dragging the visible thumb must move the tool strip and stay synchronized.");
                Harness.Check(fixedButtons.Select(Center).SequenceEqual(fixedPositions),
                    "Outline, Find, Bold, Italic and Expand must stay in place when the toolbar scrolls.");

                Activate(outline);
                var popup = window.OpenedPopups.Single();
                var heading = popup.Child!.GetVisualDescendants().OfType<ListBoxItem>().Single();
                var root = TopLevel.GetTopLevel(heading)!;
                var target = heading.TranslatePoint(new Rect(heading.Bounds.Size).Center, root)!.Value;
                if (compact)
                {
                    using var touch = root.TouchBegin(target, RawInputModifiers.None);
                    root.TouchEnd(touch, target, RawInputModifiers.None);
                }
                else
                {
                    root.MouseDown(target, MouseButton.Left, RawInputModifiers.None);
                    root.MouseUp(target, MouseButton.Left, RawInputModifiers.None);
                }
                Harness.RunFor(70);
                Harness.Check(!popup.IsOpen && script.CaretOffset == 0,
                    "The visible outline must navigate directly even after scrolling to the last tools.");

                script.Select(original.IndexOf("Opening", StringComparison.Ordinal), "Opening".Length);
                Activate(bold);
                Harness.Check(script.Text == "# Scene\n\n**Opening** shot" && script.SelectedText == "Opening",
                    "Formatting must apply to the selected word and keep the selection.");
                Activate(italic);
                Harness.Check(script.Text == "# Scene\n\n***Opening*** shot", "Italic must stay reachable after using Bold.");
                window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                Harness.RunFor(65);
                Harness.Check(script.Text == original, "Undo must reverse both toolbar edits.");

                Drag(Center(thumb), rail.TranslatePoint(new Point(4, rail.Bounds.Height / 2), window)!.Value);
                Harness.Check(tools.Offset.X < 1, "The thumb must return the toolbar to its starting position.");
                if (compact)
                {
                    var start = tools.TranslatePoint(new Point(tools.Bounds.Width / 2, 20), window)!.Value;
                    var end = tools.TranslatePoint(new Point(-70, 20), window)!.Value;
                    using var touch = window.TouchBegin(start, RawInputModifiers.None);
                    Harness.RunFor(30);
                    for (var step = 1; step <= 5; step++)
                    {
                        window.TouchMove(touch, start + (end - start) * (step / 5.0), RawInputModifiers.None);
                        Harness.RunFor(30);
                    }
                    window.TouchEnd(touch, end, RawInputModifiers.None);
                    Harness.RunFor(250);
                }
                else
                {
                    window.MouseWheel(Center(bold), new Vector(0, -2));
                    Harness.RunFor(70);
                }
                Harness.Check(tools.Offset.X > 0 && Math.Abs(rail.Value - tools.Offset.X) < 1 &&
                    fixedButtons.Select(Center).SequenceEqual(fixedPositions),
                    $"Swiping or wheeling must scroll the tools while keeping the visible rail and pinned controls in sync. " +
                    $"Width={width}, tools={tools.Bounds}, scroll={tools.Offset.X}, rail={rail.Value}, " +
                    $"pinned={fixedButtons.Select(Center).SequenceEqual(fixedPositions)}.");

                if (!compact)
                {
                    Activate(expand);
                    Harness.Check(!rail.IsVisible, "A fully expanded desktop script must hide the track when all tools fit.");
                    Activate(VisibleButton(view, "Restore workspace"));
                    Harness.Check(rail.IsVisible, "Restoring the split desktop workspace must bring the track back.");
                }

                bool InsideToolbar(Control control)
                {
                    var origin = control.TranslatePoint(default, tools)!.Value;
                    return origin.X >= 0 && origin.X + control.Bounds.Width <= tools.Bounds.Width;
                }

                Point Center(Control control) => control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;

                void Drag(Point start, Point end)
                {
                    if (compact)
                    {
                        using var touch = window.TouchBegin(start, RawInputModifiers.None);
                        window.TouchMove(touch, start + (end - start) * .55, RawInputModifiers.None);
                        window.TouchMove(touch, end, RawInputModifiers.None);
                        window.TouchEnd(touch, end, RawInputModifiers.None);
                    }
                    else
                    {
                        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
                        window.MouseMove(end);
                        window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
                    }
                    Harness.RunFor(220);
                }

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
