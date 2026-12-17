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
    public static void MobileHistoryBar()
    {
        var editor = new EditorView(new FakeBackend(), compact: true);
        var window = Harness.Show(editor, 390, 844);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync("mobile-history"));
            var bar = editor.GetVisualDescendants().OfType<WorkspaceToolbar>().Single();
            foreach (var width in new[] { 320, 360, 375, 390, 412, 430, 480, 720 })
            {
                window.Width = width;
                window.UpdateLayout();
                Harness.Pump();
                var buttons = bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                Harness.Check(buttons.Contains(bar.Undo) && buttons.Contains(bar.Redo) && buttons.Contains(bar.Inspector),
                    $"Core editing controls must remain visible at {width}.");
                var areas = buttons.Select(b => new Rect(b.TranslatePoint(default, bar)!.Value, b.Bounds.Size)).OrderBy(a => a.X).ToArray();
                Harness.Check(areas.All(r => r.Left >= 0 && r.Right <= bar.Bounds.Width + .5 && r.Height >= 40 && r.Width >= 40),
                    $"Buttons must fit the touch bar at {width}. {string.Join(" | ", areas)}");
                Harness.Check(areas.Zip(areas.Skip(1)).All(pair => pair.First.Right <= pair.Second.Left + .5 &&
                    Math.Abs(pair.First.Center.Y - pair.Second.Center.Y) < 3), "Buttons should stay in a single non-overlapping row.");
            }
            window.Width = 390;
            window.UpdateLayout();
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            script.TextArea.Focus();
            window.KeyTextInput("A");
            Harness.Pump();
            Harness.Check(bar.Undo.IsEnabled && !bar.Redo.IsEnabled, "Script edits must enable the global undo action.");
            Click(window, VisibleButton(editor, "Video"));
            Click(window, bar.Undo);
            Harness.Check(script.Text == "" && bar.Redo.IsEnabled, "Undo must reach the script from Video.");
            Click(window, VisibleButton(editor, "Media"));
            Click(window, bar.Redo);
            Harness.Check(script.Text == "A", "Redo must restore the script from Media.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    public static void WorkspaceStress()
    {
        var first = "workspace-a-" + Guid.NewGuid().ToString("N")[..8];
        var second = "workspace-b-" + Guid.NewGuid().ToString("N")[..8];
        // Earlier scenarios also create workspaces. Reproduce a list that requires scrolling
        // even when this test runs on its own.
        for (var index = 0; index < 12; index++)
            Directory.CreateDirectory(Path.Combine(AppData.Root, "workspaces", $"a-fixture-{index:D2}"));
        SeedWorkspace(first, "First Ω", 7000);
        SeedWorkspace(second, "Second 世界", 9000);
        var editor = new EditorView(new FakeBackend());
        var host = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var settings = editor.DesktopSettingsButton;
        settings.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        settings.MinHeight = 37;
        host.Children.Add(settings);
        Grid.SetRow(editor, 1);
        host.Children.Add(editor);
        var window = Harness.Show(host, 1280, 800);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(first));
            foreach (var size in new[] { new Size(1280, 800), new Size(810, 535) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                window.UpdateLayout();
                Harness.Pump();
                var random = new Random(12345);
                editor.DesktopShowSection("Media");
                var expected = "Media";
                for (var index = 0; index < 500; index++)
                {
                    var tab = new[] { "Media", "Script", "Export" }[random.Next(3)];
                    expected = expected == tab ? "Video" : tab;
                    Click(window, VisibleButton(editor, tab));
                    var stateRead = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                    Harness.Wait(stateRead);
                    Harness.Check(System.Text.Json.JsonSerializer.SerializeToElement(stateRead.Result).GetProperty("workspace").GetString() == expected,
                        "Workspace tab click did not select " + tab);
                    if (index % 25 == 0)
                    {
                        Click(window, VisibleButton(editor, "Account"));
                        var pane = editor.GetVisualDescendants().OfType<WorkspacePane>().First();
                        Harness.Check(pane.IsOpen, "Account click must open the pane.");
                        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                        Harness.Pump();
                        Harness.Check(!pane.IsOpen, "Escape must close Account.");
                    }
                }
                editor.DesktopShowSection("Script");
                Harness.Pump();
                var script = editor.GetVisualDescendants().OfType<TextEditor>().Single();
                Harness.Check(script.Text == "First Ω", "Workspace switches must preserve the first script.");
                Click(window, script);
                window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
                Harness.Check(script.SelectedText == "First Ω", "Script selection must be present before opening overlays.");
                Click(window, settings);
                if (size.Width == 810)
                {
                    SaveWorkspaceFrame(window, "settings-810x535");
                }
                window.KeyTextInput("modal input");
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Harness.Pump();
                Harness.Check(script.Text == "First Ω", "Typing while Settings is open must not edit a hidden script.");
                Harness.Check(script.IsKeyboardFocusWithin && script.SelectedText == "First Ω", "Closing Settings must restore script focus and selection.");
                Harness.Check(!settings.Classes.Contains("current"), "Escape must deselect the settings gear.");
                Click(window, settings);
                Harness.Check(settings.Classes.Contains("current") && !editor.DesktopCanEditScript, "The gear must show active while settings cover the workspace.");
                Click(window, settings);
                Harness.Check(!settings.Classes.Contains("current") && editor.DesktopCanEditScript &&
                    script.IsKeyboardFocusWithin && script.SelectedText == "First Ω", "Clicking the gear again must restore the script and selection.");
                Click(window, VisibleButton(editor, "Projects"));
                var projectSettings = editor.GetVisualDescendants().OfType<Button>().First(button =>
                    button.IsEffectivelyVisible && Equals(button.Content, "Settings"));
                Click(window, projectSettings);
                Harness.Check(settings.Classes.Contains("current"), "Settings opened from Projects must also activate the gear.");
                Click(window, settings);
                Harness.Check(!settings.Classes.Contains("current") && projectSettings.IsEffectivelyVisible && !editor.DesktopCanEditScript,
                    "The gear must close only the topmost settings layer.");
                Click(window, projectSettings);
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Harness.Pump();
                Harness.Check(!editor.DesktopCanEditScript, "First Escape must close Settings and leave Projects open.");
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Harness.Pump();
                Harness.Check(editor.DesktopCanEditScript, "Escape from Projects must return to the active editor.");
                Harness.Check(script.IsKeyboardFocusWithin && script.SelectedText == "First Ω", "Closing Projects must restore script focus and selection.");
                if (size.Width == 810)
                {
                    var timeline = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
                    ClickAt(window, timeline, new Point(50, TimelineSurface.RulerHeight + 10));
                    Click(window, VisibleButton(editor, "Inspector"));
                    Harness.Wait(Task.Delay(250));
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick(20);
                    window.UpdateLayout();
                    Harness.Pump();
                    var close = VisibleButton(editor, "Close panel");
                    var closeRight = close.TranslatePoint(new Point(close.Bounds.Width, 0), window);
                    Harness.Check(closeRight is { X: <= 810 }, $"The Inspector close button must fit inside the window: {closeRight}, window {window.Bounds}, editor {editor.Bounds}.");
                    foreach (var name in new[] { "Current time", "Total duration" })
                    {
                        var timecode = editor.GetVisualDescendants().OfType<TextBlock>().Single(block =>
                            block.IsEffectivelyVisible && AutomationProperties.GetName(block) == name);
                        var renderedText = new Avalonia.Media.FormattedText(timecode.Text!, System.Globalization.CultureInfo.InvariantCulture,
                            Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(timecode.FontFamily), timecode.FontSize,
                            Avalonia.Media.Brushes.White);
                        Harness.Check(timecode.Bounds.Width >= renderedText.Width, "Both preview timecodes must fit at the narrow window width.");
                    }
                    SaveWorkspaceFrame(window, "inspector-810x535");
                    EditorStrings.SetLanguage("ru");
                    Harness.Pump();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                    Harness.Check(editor.GetVisualDescendants().OfType<TextBlock>().Any(block =>
                        block.IsEffectivelyVisible && block.Text == "Ожидание файла"), "The missing-video message must update to Russian.");
                    var opacity = editor.GetVisualDescendants().OfType<TextBlock>().First(block =>
                        block.IsEffectivelyVisible && block.Text == "Непрозрачность");
                    var opacityText = new Avalonia.Media.FormattedText(opacity.Text!, System.Globalization.CultureInfo.InvariantCulture,
                        Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(opacity.FontFamily), opacity.FontSize,
                        Avalonia.Media.Brushes.White);
                    Harness.Check(opacity.Bounds.Width >= opacityText.Width, "The Russian opacity label must fit without breaking a word.");
                    SaveWorkspaceFrame(window, "inspector-ru-810x535");
                    EditorStrings.SetLanguage("en");
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Harness.Pump();
                }
                SaveWorkspaceFrame(window, $"{(int)size.Width}x{(int)size.Height}");
            }
            OpenWorkspaceThroughProjects(window, editor, second, requireScrolled: true);
            editor.DesktopShowSection("Script");
            Harness.Pump();
            var secondScript = editor.GetVisualDescendants().OfType<TextEditor>().Single();
            Harness.Check(secondScript.Text == "Second 世界", "Opening the second project must show its own script.");
            CheckClipDuration(editor, 9000);
            OpenWorkspaceThroughProjects(window, editor, first, requireScrolled: true);
            editor.DesktopShowSection("Script");
            Harness.Pump();
            Harness.Check(editor.GetVisualDescendants().OfType<TextEditor>().Single().Text == "First Ω", "Returning must restore the first project script.");
            CheckClipDuration(editor, 7000);
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }
    }

    private static void SeedWorkspace(string id, string text, long duration)
    {
        var open = ProjectConnection.OpenLocalAsync(id, Path.Combine(AppData.Root, "workspaces", id));
        Harness.Wait(open);
        var project = open.Result;
        project.Project.Append(text);
        var edit = project.Timeline!.EditAsync(d =>
        {
            d.Append(new MediaAsset("missing.mp4", "Fixture", MediaKind.Video, duration, false));
            return true;
        }).AsTask();
        Harness.Wait(edit);
        Harness.Wait(project.DisposeAsync().AsTask());
    }

    private static Button VisibleButton(EditorView editor, string name) =>
        editor.GetVisualDescendants().OfType<Button>().First(button =>
            button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);

    private static void CheckClipDuration(EditorView editor, long duration)
    {
        var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
        Harness.Wait(read);
        var state = System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
        var clip = state.GetProperty("clips")[0];
        Harness.Check(clip.GetProperty("StartMs").GetInt64() == 0 && clip.GetProperty("LengthMs").GetInt64() == duration,
            "Project switching must preserve each timeline clip's position and duration.");
    }

    private static void OpenWorkspaceThroughProjects(Window window, EditorView editor, string id, bool requireScrolled = false)
    {
        Click(window, VisibleButton(editor, "Projects"));
        Click(window, ProjectCardInView(window, editor, id, requireScrolled));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            Harness.Pump();
            try
            {
                var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(read);
                if (System.Text.Json.JsonSerializer.SerializeToElement(read.Result).GetProperty("project").GetString() == id) return;
            }
            catch (InvalidOperationException) { }
            Thread.Sleep(5);
        }
        throw new TimeoutException("Project did not open via the Projects screen: " + id);
    }

    private static Button ProjectCardInView(Window window, EditorView editor, string id, bool requireScrolled = false)
    {
        var target = VisibleButton(editor, "Open " + id);
        var scroll = target.GetVisualAncestors().OfType<ScrollViewer>().First();
        var scrollPoint = scroll.TranslatePoint(new Point(scroll.Bounds.Width / 2, scroll.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("Projects list is not attached to window.");
        bool IsClickable()
        {
            var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            if (center is not { } point || point.X < 0 || point.Y < 0 || point.X >= window.Bounds.Width || point.Y >= window.Bounds.Height) return false;
            var hit = window.InputHitTest(point) as Visual;
            return hit == target || hit?.GetVisualAncestors().Contains(target) == true;
        }
        if (requireScrolled && id.StartsWith("workspace-b-", StringComparison.Ordinal))
        {
            var before = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Harness.Check(!IsClickable(), $"The populated list must initially place the second project outside hit-testable view: {before}, window {window.Bounds}.");
            Console.WriteLine($"Projects card before scrolling: {before}; viewport window {window.Bounds.Size}.");
        }
        var furthestScroll = scroll.Offset.Y;
        for (var step = 0; step < 60 && !IsClickable(); step++)
        {
            var position = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            window.MouseMove(scrollPoint);
            window.MouseWheel(scrollPoint, new Vector(0, position is { } point && point.Y < scrollPoint.Y ? 3 : -3));
            Harness.Pump();
            window.UpdateLayout();
            furthestScroll = Math.Max(furthestScroll, scroll.Offset.Y);
        }
        Harness.Check(IsClickable(), "The project card must be in the viewport and receive input before clicking.");
        if (requireScrolled) Harness.Check(furthestScroll > 0, "The populated project list must have been scrolled.");
        return target;
    }

    private static void SaveWorkspaceFrame(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("ANIMASTORY_INTERACTION_SCREENSHOTS");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        using var file = File.Create(Path.Combine(directory, "animastory-workspace-" + name + ".png"));
        frame?.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
