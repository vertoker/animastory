using Animastory;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void StillImageImportAndPreview()
    {
        var root = Path.Combine(Harness.Directory, "still-image");
        var open = ProjectConnection.OpenLocalAsync("still-image", root);
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var editor = new TimelineEditor(new FakeBackend(), false);
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        layout.Children.Add(editor.Preview);
        Grid.SetColumn(editor.Inspector, 1);
        layout.Children.Add(editor.Inspector);
        var window = Harness.Show(layout, 900, 500);
        try
        {
            editor.SetWorkspace(workspace);
            var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
            using var png = new MemoryStream(bytes);
            var import = editor.ImportAsync(png, "still.png", null, null);
            Harness.Wait(import);
            var clip = import.Result;
            Harness.Check(clip.Asset.IsStill && clip.Asset.Kind == MediaKind.Video && clip.LengthMs == 5000 && !clip.Asset.HasAudio, "Image metadata or default duration is wrong.");
            window.UpdateLayout(); Harness.Pump();
            var duration = editor.Inspector.GetVisualDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Image duration seconds");
            var set = editor.Inspector.GetVisualDescendants().OfType<Button>()
                .Single(control => AutomationProperties.GetName(control) == "Set image duration");
            duration.Value = 12.5m;
            set.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.LengthMs == 12500);
            Harness.Check(workspace.Snapshot().FindClip(clip.Id)?.LengthMs == 12500, "Image duration must be extendable in the inspector.");
            var input = duration.GetVisualDescendants().OfType<TextBox>().Single();
            Harness.Check(TextInputOptions.GetContentType(input) == TextInputContentType.Number &&
                TextInputOptions.GetReturnKeyType(input) == TextInputReturnKeyType.Done,
                "The duration field must have a signed decimal keypad and a Done key.");
            void TypeDuration(string value)
            {
                input.Focus();
                Harness.Pump();
                input.SelectAll();
                window.KeyTextInput(value);
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Harness.Pump();
            }
            TypeDuration("12,25");
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.LengthMs == 12250);
            TypeDuration("12.5");
            WaitUntil(() => workspace.Snapshot().FindClip(clip.Id)?.LengthMs == 12500);
            TypeDuration("1,2.3");
            Harness.Check(workspace.Snapshot().FindClip(clip.Id)?.LengthMs == 12500,
                "An ambiguous numeric entry must not become a different duration on Enter.");
            editor.Seek(9000);
            WaitUntil(() => editor.Preview.GetVisualDescendants().OfType<Image>().Any(image => image.IsVisible && image.Source is not null));
            var shown = editor.Preview.GetVisualDescendants().OfType<Image>().Single(image => image.IsVisible && image.Source is not null);
            Harness.Check(shown.Source is not null && editor.Position == 9000, "Extended image must appear at its playhead position.");
            var layer = workspace.EditAsync(doc =>
            {
                var track = doc.AddTrack(MediaKind.Video);
                var overlay = doc.Insert(clip.Asset, track.Id, 0);
                doc.SetAppearance(overlay.Id, new ClipAppearance(0.5, 0.1, 0, 0.7));
                return overlay;
            }).AsTask();
            Harness.Wait(layer);
            editor.Seek(2000);
            WaitUntil(() => editor.Preview.GetVisualDescendants().OfType<Image>().Count(image => image.IsVisible && image.Source is not null) == 2);
            var overlayImage = editor.Preview.GetVisualDescendants().OfType<Image>()
                .Single(image => image.IsVisible && image.Source is not null && Math.Abs(image.Opacity - 0.7) < 0.001);
            Harness.Check(overlayImage.RenderTransform is MatrixTransform { Matrix.M11: 0.5 }, "Image appearance must use the same positioning as video layers.");
            var split = workspace.EditAsync(doc => doc.Split(clip.Id, 8000)).AsTask();
            Harness.Wait(split);
            Harness.Check(split.Result is not null && workspace.Snapshot().Clips.Count == 3, "Extended images must remain splittable.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
        var reopen = ProjectConnection.OpenLocalAsync("still-image", root);
        Harness.Wait(reopen);
        try { Harness.Check(reopen.Result.Timeline!.Snapshot().Clips.All(clip => clip.Asset.IsStill), "Image type must survive reopening."); }
        finally { Harness.Wait(reopen.Result.DisposeAsync().AsTask()); }
    }
}
