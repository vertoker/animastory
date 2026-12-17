using System.Text.Json;
using Animastory;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;

internal static partial class Scenarios
{
    public static void ReplaceClipSourceKeepsEditAndScriptLink()
    {
        const string project = "replace-source";
        var open = ProjectConnection.OpenLocalAsync(project, Path.Combine(AppData.Root, "workspaces", project));
        Harness.Wait(open);
        var connection = open.Result;
        var timeline = connection.Timeline!;
        const string paragraph = "The replacement keeps this shot in place.";
        connection.Project.Append(paragraph);
        var appearance = new ClipAppearance(1.2, .15, -.2, .8, -10, .9);
        var create = timeline.EditAsync(model =>
        {
            var original = model.Insert(new MediaAsset("draft.mp4", "Draft.mp4", MediaKind.Video, 5500, false), TimelineDocument.MainVideo.Id, 1000);
            model.TrimStart(original.Id, 1500);
            model.SetAppearance(original.Id, appearance);
            var next = model.Insert(new MediaAsset("scene-two.mp4", "Next scene.mp4", MediaKind.Video, 2000, false), TimelineDocument.MainVideo.Id, 6500);
            return (Original: model.FindClip(original.Id)!, Next: next);
        }).AsTask();
        Harness.Wait(create);
        var (clip, neighbor) = create.Result;
        connection.Project.AttachClip(0, paragraph.Length, clip.Id, clip.Asset.Name);
        Register("Finished.mp4", 6000, MediaKind.Video, 1);
        Register("Short.mp4", 1000, MediaKind.Video, 2);
        Register("Audio.wav", 8000, MediaKind.Audio, 3);
        Harness.Wait(connection.DisposeAsync().AsTask());

        var editor = new EditorView(new FakeBackend());
        var window = Harness.Show(editor, 1180, 750);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(project));
            editor.DesktopShowSection("Script");
            Harness.Pump();
            editor.GetVisualDescendants().OfType<TextEditor>().Single().CaretOffset = 6;
            Harness.Pump();
            Harness.Check(editor.GetVisualDescendants().OfType<Button>().Any(button =>
                button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Linked to script Draft.mp4"),
                "The test must display the original script link.");
            var surface = editor.GetVisualDescendants().OfType<TimelineSurface>().Single();
            var point = surface.TranslatePoint(new Point(240, TimelineSurface.RulerHeight + 16), window)!.Value;
            Click(window, point, MouseButton.Right);
            var menu = (MenuFlyoutPresenter)window.OpenedPopups.Single().Child!;
            var command = menu.Items.OfType<MenuItem>().Single(item => item.Header is Grid header &&
                header.Children.OfType<TextBlock>().Any(label => label.Text == "Replace source"));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitUntil(() => editor.GetVisualDescendants().OfType<ClipSourcePickerView>().Any());
            var picker = editor.GetVisualDescendants().OfType<ClipSourcePickerView>().Single();
            var list = picker.GetVisualDescendants().OfType<ListBox>().Single();
            Harness.Check(list.Items.OfType<MediaAsset>().Single().Name == "Finished.mp4",
                "Replacement must exclude shorter, cross-type, or unavailable sources.");
            var action = picker.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Replace source"));
            Harness.Check(!action.IsEnabled, "Replacement must wait for an explicit choice.");
            list.SelectedIndex = 0;
            Harness.Check(action.IsEnabled, "A compatible source must enable confirmation.");
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => surface.Document.FindClip(clip.Id)?.Asset.Name == "Finished.mp4");
            var replacement = surface.Document.FindClip(clip.Id)!;
            Harness.Check(replacement == clip with { Asset = replacement.Asset, InMs = 0 } &&
                surface.Document.FindClip(neighbor.Id) == neighbor,
                "Only the source and source offset may change during replacement.");
            WaitUntil(() => editor.GetVisualDescendants().OfType<Button>().Any(button =>
                button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Linked to script Finished.mp4"));
            editor.DesktopUndo();
            WaitUntil(() => surface.Document.FindClip(clip.Id) == clip);
            editor.DesktopRedo();
            WaitUntil(() => surface.Document.FindClip(clip.Id) == replacement);
            var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
            Harness.Wait(read);
            var state = JsonSerializer.SerializeToElement(read.Result);
            Harness.Check(state.GetProperty("links")[0].GetProperty("TimelineClipId").GetGuid() == clip.Id,
                "Undo and redo must preserve the original script link identity.");
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }

        void Register(string name, long duration, MediaKind kind, byte seed)
        {
            using var bytes = new MemoryStream([seed]);
            Harness.Wait(timeline.ImportAssetAsync(bytes, name, (_, _) => Task.FromResult(new MediaInfo(kind, duration, kind == MediaKind.Audio)),
                CancellationToken.None));
        }
    }
}
