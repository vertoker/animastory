using System.Diagnostics;
using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void TimelineEditingDuringPlayback()
    {
        var path = Path.Combine(Harness.Directory, "timeline-editing-playback");
        var open = ProjectConnection.OpenLocalAsync("timeline-editing-playback", path);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var setup = workspace.EditAsync(doc =>
        {
            var asset = new MediaAsset("edit.mp4", "Fixture", MediaKind.Video, 4000, true);
            var track = doc.Tracks[0];
            return (doc.Insert(asset, track.Id, 0), doc.Insert(asset, track.Id, 5000));
        }).AsTask();
        Harness.Wait(setup);
        var (original, untouched) = setup.Result;
        var editor = new TimelineEditor(new FakeBackend(), false);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,*") };
        grid.Children.Add(editor.Preview);
        Grid.SetRow(editor.Tracks, 1);
        grid.Children.Add(editor.Tracks);
        var window = Harness.Show(grid, 1100, 800);
        Window? inspectorWindow = null;
        Guid splitId = default;
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var surface = editor.Tracks.GetVisualDescendants().OfType<TimelineSurface>().Single();
            Point At(long time) => surface.TranslatePoint(new Point(time * surface.PixelsPerMs,
                TimelineSurface.RulerHeight + 20), window)!.Value;
            var play = editor.Preview.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Play");
            Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
            Click(window, At(1000));
            Harness.Check(surface.Selection == original.Id && editor.Position == 1000, "Click must select the clip and seek to 1 s.");
            Click(window, Center(play));
            Harness.Check(editor.IsPlaying, "Playback must start through the routed play button.");
            var playStart = editor.Position;
            Harness.RunFor(150);
            Harness.Check(editor.Position > playStart, "Playback position must advance while the dispatcher runs.");
            Click(window, At(1500));
            Harness.Check(surface.Selection is null, "Clicking the selected clip must deselect it during playback.");
            Click(window, At(1500));
            Harness.Check(surface.Selection == original.Id && editor.IsPlaying, "Selecting during playback must keep playback running.");
            inspectorWindow = Harness.Show(editor.Inspector, 600, 700);
            var opacityLabel = editor.Inspector.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "Opacity");
            var opacityHandle = opacityLabel.GetVisualAncestors().OfType<Border>().First();
            var opacityPoint = opacityHandle.TranslatePoint(new Point(20, opacityHandle.Bounds.Height / 2), inspectorWindow)!.Value;
            inspectorWindow.MouseMove(opacityPoint); inspectorWindow.MouseDown(opacityPoint, MouseButton.Left);
            inspectorWindow.MouseMove(opacityPoint - new Vector(20, 0));
            inspectorWindow.MouseUp(opacityPoint - new Vector(20, 0), MouseButton.Left);
            Harness.Check(editor.HasPendingAppearance, "Released opacity edit must be pending before its debounce.");
            var pendingOpacity = editor.Inspector.GetVisualDescendants().OfType<Slider>()
                .Single(slider => AutomationProperties.GetName(slider) == "Opacity").Value / 100;
            Harness.Check(pendingOpacity < 1, "The opacity gesture must change the preview value.");
            var splitAt = editor.Position;
            var historyBefore = connection.Session.Actions.Count;
            var writer = (SemaphoreSlim)typeof(TimelineEditor).GetField("appearanceWriter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;
            writer.Wait();
            try
            {
                Harness.Check(editor.RunShortcut(AppCommand.Split, false), "Split must be available inside the selected clip.");
                Harness.Check(!editor.IsPlaying, "A split must pause immediately before waiting for pending edits.");
                Harness.Check(!editor.RunShortcut(AppCommand.Split, false), "A duplicate split must not be queued while the first is pending.");
                editor.Seek(splitAt + 100);
            }
            finally { writer.Release(); }
            WaitUntil(() => workspace.Snapshot().Clips.Count == 3 && !editor.IsPlaying);
            var snapshot = workspace.Snapshot();
            var left = snapshot.FindClip(original.Id)!;
            var right = snapshot.Clips.Single(c => c.Id != original.Id && c.Id != untouched.Id);
            splitId = right.Id;
            Harness.Check(left.StartMs == 0 && left.LengthMs == splitAt && right.StartMs == splitAt &&
                right.InMs == splitAt && right.LengthMs == 4000 - splitAt && surface.Selection == right.Id && editor.Position == splitAt + 100,
                "Split must use the original position, select the right clip and retain a later user seek.");
            Harness.Check(left.Visual.Opacity == pendingOpacity && right.Visual.Opacity == pendingOpacity,
                $"Both split clips must retain the pending opacity: left {left.Visual.Opacity}, right {right.Visual.Opacity}.");
            var actions = connection.Session.Actions;
            var appearanceAction = actions.Single(a => a.Action == "Adjusted clip appearance");
            var splitAction = actions.Single(a => a.Action == "Split clip");
            Harness.Check(actions.Count == historyBefore + 2 && splitAction.ParentIds?.Contains(appearanceAction.Id.ToString("N"), StringComparison.Ordinal) == true,
                "Appearance must be recorded before a single split in project history.");
            editor.Seek(splitAt);
            Harness.Check(!editor.RunShortcut(AppCommand.Split, false) && !editor.RunShortcut(AppCommand.TrimStart, false),
                "Commands must be disabled at the clip start boundary.");
            Click(window, Center(play));
            Harness.Check(editor.IsPlaying, "Playback must resume after splitting.");
            editor.Seek(splitAt + 400);
            Harness.Check(editor.RunShortcut(AppCommand.TrimStart, false), "Trim start must be available within the right clip.");
            WaitUntil(() => workspace.Snapshot().FindClip(right.Id)?.StartMs == splitAt + 400 && !editor.IsPlaying);
            right = workspace.Snapshot().FindClip(right.Id)!;
            Harness.Check(right.InMs == splitAt + 400 && right.LengthMs == 4000 - splitAt - 400 && editor.Position == splitAt + 400,
                "Trim start must update timeline and source positions together.");
            editor.Seek(splitAt + 700);
            Harness.Check(editor.RunShortcut(AppCommand.TrimEnd, false), "Trim end must be available inside the clip.");
            WaitUntil(() => workspace.Snapshot().FindClip(right.Id)?.EndMs == splitAt + 700);
            right = workspace.Snapshot().FindClip(right.Id)!;
            Harness.Check(right.InMs == splitAt + 400 && right.LengthMs == 300 && surface.Selection == right.Id,
                "Trim end must preserve source in and selected clip.");
            Harness.Check(!editor.RunShortcut(AppCommand.TrimEnd, false), "Trim end must be disabled exactly at the end boundary.");
            Click(window, At(4500));
            Harness.Check(surface.Selection is null && editor.Position == 4500, "Clicking a gap must clear the selection.");
            Harness.Check(!editor.RunShortcut(AppCommand.Split, false) && !editor.RunShortcut(AppCommand.TrimEnd, false),
                "Editing commands must not affect a clip while the playhead is in a gap.");
            Harness.Check(workspace.Snapshot().FindClip(untouched.Id) == untouched, "Editing must not change the unrelated clip.");
            Console.WriteLine("TimelineEditingDuringPlayback: routed selection and play, split and two trims, boundaries and gap validated.");
        }
        finally
        {
            editor.Dispose(); inspectorWindow?.Close(); window.Close();
            Harness.Wait(connection.DisposeAsync().AsTask());
        }
        var reopen = ProjectConnection.OpenLocalAsync("timeline-editing-playback", path);
        Harness.Wait(reopen);
        try
        {
            var saved = reopen.Result.Timeline!.Snapshot();
            Harness.Check(saved.Clips.Count == 3 && saved.FindClip(splitId) is { LengthMs: 300 } && saved.FindClip(untouched.Id) == untouched,
                "Reopening must preserve the edits and the unrelated clip.");
        }
        finally { Harness.Wait(reopen.Result.DisposeAsync().AsTask()); }
    }
}
