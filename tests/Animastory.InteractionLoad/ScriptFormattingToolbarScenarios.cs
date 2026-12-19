using Animastory;
using Avalonia;
using Avalonia.Automation;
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
        foreach (var (width, compact) in new[] { (280, true), (320, true), (810, false), (1240, false) })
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
                Harness.RunFor(100);
                window.UpdateLayout();
                var script = view.GetVisualDescendants().OfType<TextEditor>().Single();
                var bold = VisibleButton(view, "Bold");
                var italic = VisibleButton(view, "Italic");
                var outline = VisibleButton(view, "Script outline");
                var find = VisibleButton(view, "Find in script");
                var expand = VisibleButton(view, "Expand panel");
                var fixedButtons = new[] { outline, find, bold, italic, expand };
                var fixedPositions = fixedButtons.Select(Center).ToArray();
                var tray = view.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "ScriptExtraTools");
                var rail = view.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Name == "ScriptToolsScrollBar");
                SaveWorkspaceFrame(window, $"script-format-{width}");
                Harness.Check(fixedButtons.All(Reachable), $"The essential tools must be fully visible at {width}px. " +
                    string.Join("; ", fixedButtons.Where(button => !Reachable(button)).Select(button =>
                        $"{AutomationProperties.GetName(button)} {Center(button)} {button.Bounds.Size} hit {window.InputHitTest(Center(button))?.GetType().Name}")));

                if (compact || width == 810)
                {
                    var more = VisibleButton(view, "More script tools");
                    var textTop = script.TranslatePoint(default, window)!.Value.Y;
                    Harness.Check(!tray.IsVisible && !rail.IsEffectivelyVisible && Reachable(more),
                        "A narrow editor must begin with a reachable disclosure button and no extra rows.");
                    if (width >= 320)
                        Harness.Check(Reachable(VisibleButton(view, "Link clip to script")),
                            "Linking a clip must remain a one-tap action when there is room.");

                    var caret = script.CaretOffset;
                    Activate(more);
                    Harness.Check(tray.IsEffectivelyVisible && script.TranslatePoint(default, window)!.Value.Y > textTop &&
                        tray.TranslatePoint(new Point(0, tray.Bounds.Height), window)!.Value.Y <= script.TranslatePoint(default, window)!.Value.Y &&
                        script.CaretOffset == caret && !view.CanUndoEdit,
                        "Opening more tools must make room above the script without editing it or moving its caret.");
                    Harness.Check(fixedButtons.Select(Center).SequenceEqual(fixedPositions),
                        "Opening the additional tools must keep the primary controls in place.");
                    var extraNames = new[] { "Live Preview", "Link clip to script", "Follow spoken words", "Script text size",
                        "Highlight", "Headings and lists", "Strikethrough", "Inline code", "Code block", "Insert table", "Insert callout" };
                    foreach (var name in extraNames)
                    {
                        var tool = VisibleButton(view, name);
                        Harness.Check(Reachable(tool) && (!compact || tool.Bounds.Width >= 44 && tool.Bounds.Height >= 44) &&
                            ToolTip.GetTip(tool) is not null,
                            $"{name} must be a separate, fully reachable tool at {width}px.");
                    }
                    if (!compact && OperatingSystem.IsWindows())
                        Harness.Check(Reachable(VisibleButton(view, "Narrate selected text")), "The narrow Windows editor must retain narration.");
                    CheckPackedRows();
                    SaveWorkspaceFrame(window, $"script-extra-{width}");

                    // Resize with the panel open across both the slot and row-count thresholds.
                    if (width is 320 or 810)
                    {
                        var widths = compact ? new[] { 280, 300, 312, 320, 360, 390, 420, 480, width }
                            : new[] { 860, 920, 950, width };
                        foreach (var next in widths)
                        {
                            window.Width = next;
                            window.UpdateLayout();
                            Harness.RunFor(100);
                            window.UpdateLayout();
                            CheckPackedRows();
                            Harness.Check(fixedButtons.All(Reachable) && Reachable(more) && script.CaretOffset == caret,
                                "Resizing the open panel must preserve the main actions and script caret.");
                            SaveWorkspaceFrame(window, $"script-packed-{next}");
                        }
                    }

                    script.Select(original.IndexOf("Opening", StringComparison.Ordinal), "Opening".Length);
                    Activate(VisibleButton(view, "Highlight"));
                    Harness.Check(script.Text == "# Scene\n\n==Opening== shot" && script.SelectedText == "Opening" && tray.IsVisible,
                        "Applying an additional format must keep the selection and panel available.");
                    Undo();
                    Harness.Check(script.Text == original, "Undo must restore the script after using the expanded panel.");
                    SelectOutline();
                    CheckBoldItalic();

                    Activate(more);
                    Harness.Check(!tray.IsVisible && Math.Abs(script.TranslatePoint(default, window)!.Value.Y - textTop) < 1,
                        "Collapsing the panel must return its space to the script.");
                    Activate(more);
                    Activate(find);
                    var findRow = view.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "ScriptFindBar");
                    Harness.Check(!tray.IsVisible && findRow.IsVisible,
                        "Opening Find must close the tools so they cannot crowd the search field.");
                    Activate(more);
                    Harness.Check(tray.IsVisible && !findRow.IsVisible,
                        "Opening the tools must close Find and preserve the script.");
                    window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                    Harness.RunFor(80);
                    Harness.Check(!tray.IsVisible && script.Text == original,
                        $"Escape must close the panel without changing the script. Width={width}, visible={tray.IsVisible}, original={script.Text == original}.");

                    Activate(more);
                    view.DesktopShowSection("Media");
                    view.DesktopShowSection("Script");
                    Harness.RunFor(80);
                    Harness.Check(!tray.IsVisible, "Returning to the script from another workspace must start with the tools collapsed.");
                    if (!compact)
                    {
                        window.Width = 1240;
                        window.UpdateLayout();
                        Harness.RunFor(150);
                        window.UpdateLayout();
                        SaveWorkspaceFrame(window, "script-extra-resized-wide");
                        Harness.Check(rail.IsEffectivelyVisible && !Reachable(more) && !tray.IsVisible,
                            $"Widening the desktop editor must restore its regular scrolling toolbar. Window {window.Bounds}, script {script.Bounds}, rail {rail.IsEffectivelyVisible}, extra {tray.IsVisible}.");
                        window.Width = width;
                        window.UpdateLayout();
                        Harness.RunFor(150);
                        window.UpdateLayout();
                        Harness.Check(Reachable(more) && !rail.IsEffectivelyVisible && !tray.IsVisible,
                            "Narrowing the desktop editor again must restore the collapsed tools button.");
                        Activate(more);
                        Harness.Check(Reachable(VisibleButton(view, "Insert table")),
                            "Tools must remain usable after crossing the responsive layout threshold.");
                        var divider = view.GetVisualDescendants().OfType<GridSplitter>()
                            .Single(splitter => splitter.Classes.Contains("workspace-divider"));
                        var dividerCenter = Center(divider);
                        DragMouse(dividerCenter, new Point(242, dividerCenter.Y));
                        Harness.Check(tray.Bounds.Width < 280, "The divider must be able to narrow the script column.");
                        CheckPackedRows();
                        SaveWorkspaceFrame(window, "script-packed-splitter");
                        dividerCenter = Center(divider);
                        DragMouse(dividerCenter, new Point(210, dividerCenter.Y));
                        Harness.Check(tray.Bounds.Width < 230 && fixedButtons.All(Reachable) && Reachable(more),
                            "A very narrow script column must still expose the main controls.");
                        CheckPackedRows();
                        SaveWorkspaceFrame(window, "script-packed-splitter-210");
                    }
                }
                else
                {
                    var tools = VisibleButton(view, "Highlight").FindAncestorOfType<ScrollViewer>()!;
                    Harness.Check(rail.IsEffectivelyVisible && rail.Maximum > 0 && !tray.IsVisible,
                        "The wide desktop workspace must retain its visible scrolling toolbar.");
                    var thumb = rail.GetVisualDescendants().OfType<Thumb>().Single();
                    var pagePoint = rail.TranslatePoint(new Point((thumb.Bounds.Width + rail.Bounds.Width) / 2, rail.Bounds.Height / 2), window)!.Value;
                    Click(window, pagePoint);
                    Harness.RunFor(100);
                    Harness.Check(tools.Offset.X > 0 && Math.Abs(rail.Value - tools.Offset.X) < 1,
                        "Clicking the desktop track must scroll the tools.");
                    DragMouse(Center(thumb), rail.TranslatePoint(new Point(rail.Bounds.Width - 8, rail.Bounds.Height / 2), window)!.Value);
                    Harness.Check(tools.Offset.X > rail.Maximum / 2 && fixedButtons.Select(Center).SequenceEqual(fixedPositions),
                        "Dragging the desktop track must preserve the primary tools.");
                    SelectOutline();
                    CheckBoldItalic();
                    DragMouse(Center(thumb), rail.TranslatePoint(new Point(4, rail.Bounds.Height / 2), window)!.Value);
                    Harness.Check(tools.Offset.X < 1, "The thumb must return the toolbar to its starting position.");
                    window.MouseWheel(Center(bold), new Vector(0, -2));
                    Harness.RunFor(70);
                    Harness.Check(tools.Offset.X > 0 && Math.Abs(rail.Value - tools.Offset.X) < 1,
                        "The mouse wheel must continue scrolling the wide desktop toolbar.");
                    Activate(expand);
                    Harness.Check(!rail.IsVisible, "The expanded desktop script must hide the track when all tools fit.");
                    Activate(VisibleButton(view, "Restore workspace"));
                    Harness.Check(rail.IsVisible, "Restoring the split workspace must bring the track back.");
                }

                void CheckPackedRows()
                {
                    Harness.Check(tray.IsEffectivelyVisible, "The tray must remain open during the resize.");
                    var primary = (Panel)outline.Parent!;
                    foreach (var panel in new[] { primary, (Panel)tray.Child! })
                    {
                        var slot = compact ? 44 : 38;
                        var buttons = panel.Children.OfType<Button>().ToArray();
                        var capacity = Math.Max(1, (int)Math.Floor(panel.Bounds.Width / slot));
                        var rows = buttons.GroupBy(button => Math.Round(Center(button).Y)).Select(row => row.Count()).ToArray();
                        Harness.Check(buttons.All(button => Reachable(button) &&
                            button.Bounds.Width >= slot && button.Bounds.Height >= slot),
                            $"All {buttons.Length} tools must fit at {panel.Bounds.Width}px.");
                        Harness.Check(rows.Length == (int)Math.Ceiling((double)buttons.Length / capacity) &&
                            rows.Max() - rows.Min() <= Math.Max(1, rows.Length - 1),
                            $"The toolbar at {panel.Bounds.Width}px must use the fewest balanced rows, actual [{string.Join(", ", rows)}].");
                        var cellWidth = panel.Bounds.Width / rows.Max();
                        Harness.Check(buttons.All(button => Math.Abs(button.Bounds.Width - cellWidth) < 1.1),
                            "Buttons must fill their equal-width cells so their full area is touchable.");
                    }
                }

                bool Reachable(Button control)
                {
                    if (!control.IsEffectivelyVisible || TopLevel.GetTopLevel(control) != window) return false;
                    var point = control.TranslatePoint(default, window)!.Value;
                    var hit = window.InputHitTest(Center(control)) as Visual;
                    return point.X >= 0 && point.Y >= 0 && point.X + control.Bounds.Width <= window.Bounds.Width + 1 &&
                        point.Y + control.Bounds.Height <= window.Bounds.Height + 1 &&
                        hit?.FindAncestorOfType<Button>(includeSelf: true) == control;
                }

                Point Center(Control control) => control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;

                void DragMouse(Point start, Point end)
                {
                    window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(end);
                    window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
                    Harness.RunFor(180);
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
                    Harness.RunFor(80);
                }

                void SelectOutline()
                {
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
                    Harness.RunFor(80);
                    Harness.Check(!popup.IsOpen && script.CaretOffset == 0,
                        "The outline must navigate directly while additional tools are available.");
                }

                void Undo()
                {
                    window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
                    Harness.RunFor(70);
                }

                void CheckBoldItalic()
                {
                    script.Select(original.IndexOf("Opening", StringComparison.Ordinal), "Opening".Length);
                    Activate(bold);
                    Harness.Check(script.Text == "# Scene\n\n**Opening** shot" && script.SelectedText == "Opening",
                        "Bold must preserve the selection and format it directly.");
                    Activate(italic);
                    Harness.Check(script.Text == "# Scene\n\n***Opening*** shot", "Italic must stay immediately available.");
                    Undo();
                    Undo();
                    Harness.Check(script.Text == original, "Undo must reverse both primary formatting edits.");
                }
            }
            finally { Harness.Wait(view.CloseProjectAsync()); window.Close(); }
        }
    }
}
