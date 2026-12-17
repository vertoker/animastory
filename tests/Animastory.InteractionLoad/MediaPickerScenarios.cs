using Animastory;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

internal static partial class Scenarios
{
    public static void PortraitMediaImportAndCancel()
    {
        const string project = "qa-portrait-picker";
        var source = new FixtureDeviceMedia();
        var settings = AppSettings.Load(Path.Combine(Harness.Directory, project + ".json"));
        var editor = new EditorView(new FakeBackend(), settings, compact: true, deviceMedia: source);
        var window = Harness.Show(editor, 320, 540);
        try
        {
            Harness.Wait(editor.OpenFromProjectsAsync(project));
            var picker = OpenPicker();
            Harness.Check(!PickerButton(picker, "Import").IsEnabled && source.Opens == 0,
                "Import must wait for a selection.");
            Click(window, PickerButton(picker, "Allow media access"));
            WaitUntil(() => source.Requests == 1 && PickerButton(picker, "Allow media access").IsEnabled);
            Harness.Check(Files(picker).ItemCount == 0 && !PickerButton(picker, "Import").IsEnabled,
                "A denial must keep the picker open and allow another request.");
            Click(window, PickerButton(picker, "Allow media access"));
            WaitUntil(() => PickerButton(picker, "Settings").IsEffectivelyVisible);
            Harness.Check(!PickerButton(picker, "Allow media access").IsEffectivelyVisible && source.Opens == 0,
                "A permanently denied request must offer Settings without importing anything.");
            Click(window, PickerButton(picker, "Settings"));
            WaitUntil(() => Files(picker).ItemCount == 3);
            Files(picker).SelectedIndex = 0;
            Harness.Check(PickerButton(picker, "Import (1)").IsEnabled && source.Opens == 0,
                "Selecting media must not read it before confirmation.");
            Click(window, PickerButton(picker, "Cancel"));
            WaitUntil(() => !editor.GetVisualDescendants().OfType<MediaPickerView>().Any());
            Harness.Check(source.Opens == 0 && State().GetProperty("clips").GetArrayLength() == 0,
                "Cancel must leave the project empty.");

            editor.DesktopShowSection("Video");
            picker = OpenPicker();
            var files = Files(picker);
            WaitUntil(() => files.ItemCount == 3);
            var kind = picker.GetVisualDescendants().OfType<ComboBox>().Single();
            kind.SelectedIndex = 3;
            Harness.Check(files.ItemCount == 2, "The image filter must exclude audio.");
            var search = picker.GetVisualDescendants().OfType<TextBox>()
                .Single(input => AutomationProperties.GetName(input) == "Search media");
            search.Text = "ALPHA";
            Harness.Pump();
            Harness.Check(files.ItemCount == 1, "Search must work with a type filter.");
            files.SelectedIndex = 0;
            search.Text = "Pictures/Second";
            Harness.Pump();
            Harness.Check(files.ItemCount == 1, "Search must also match the media folder.");
            files.SelectedItems!.Add(files.Items[0]!);
            Harness.Check(PickerButton(picker, "Import (2)").IsEnabled,
                "Changing the search must retain already selected media.");
            Click(window, PickerButton(picker, "Import (2)"));
            WaitUntil(() => State().GetProperty("clips").GetArrayLength() == 2);
            var clips = State().GetProperty("clips").EnumerateArray().Select(clip => clip.GetProperty("name").GetString());
            Harness.Check(source.Opens == 2 && clips.SequenceEqual(new[] { "Alpha.png", "Beta.png" }),
                "Only confirmed files must be imported into the timeline.");

            picker = OpenPicker();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            WaitUntil(() => !picker.IsAttachedToVisualTree());
            Harness.Check(source.Opens == 2 && State().GetProperty("clips").GetArrayLength() == 2,
                "Escape must close the picker without editing the project.");

            Harness.Wait(editor.RunAutomationAsync(new EditorCommand("seek", Project: project, TimeMs: 2500), CancellationToken.None));
            editor.DesktopShowSection("Media");
            source.IncludeExtraImage = true;
            picker = OpenPicker();
            files = Files(picker);
            WaitUntil(() => files.ItemCount == 4);
            search = picker.GetVisualDescendants().OfType<TextBox>()
                .Single(input => AutomationProperties.GetName(input) == "Search media");
            search.Text = "Gamma";
            WaitUntil(() => files.ItemCount == 1);
            files.SelectedIndex = 0;
            Click(window, PickerButton(picker, "Import (1)"));
            WaitUntil(() => State().GetProperty("media").GetArrayLength() == 2);
            var imported = State();
            Harness.Check(imported.GetProperty("clips").GetArrayLength() == 2 &&
                imported.GetProperty("positionMs").GetInt64() == 2500 &&
                imported.GetProperty("workspace").GetString() == "Media" && source.Opens == 3,
                "A library import must keep clips, the playhead, and the current workspace intact.");
            Harness.Wait(editor.OpenFromProjectsAsync(project + "-other"));
            Harness.Wait(editor.OpenFromProjectsAsync(project));
            Harness.Check(State().GetProperty("media").EnumerateArray().Any(asset =>
                asset.GetProperty("Name").GetString() == "Gamma.png" && asset.GetProperty("available").GetBoolean()),
                "An unplaced source and its file must survive closing the workspace.");

            MediaPickerView OpenPicker()
            {
                window.UpdateLayout();
                Button? importer = null;
                WaitUntil(() => (importer = editor.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                    button.IsEffectivelyVisible && button.IsEnabled &&
                    (Equals(button.Content, "Import") || AutomationProperties.GetName(button) == "Import"))) is not null);
                Click(window, importer!);
                window.UpdateLayout();
                return editor.GetVisualDescendants().OfType<MediaPickerView>().Single();
            }

            System.Text.Json.JsonElement State()
            {
                var read = editor.RunAutomationAsync(new EditorCommand("state"), CancellationToken.None);
                Harness.Wait(read);
                return System.Text.Json.JsonSerializer.SerializeToElement(read.Result);
            }
        }
        finally { Harness.Wait(editor.CloseProjectAsync()); window.Close(); }

        static ListBox Files(MediaPickerView picker) => picker.GetVisualDescendants().OfType<ListBox>().Single();
        static Button PickerButton(MediaPickerView picker, string caption) =>
            picker.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption));
    }

    private sealed class FixtureDeviceMedia : IDeviceMediaSource
    {
        private static readonly byte[] Image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
        private static readonly byte[] ExtraImage = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAKCAIAAAAy3EnLAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAGklEQVR4nGNkYPjHQApgIUk1w6gG4gDtgxUACZgBJEVOKb0AAAAASUVORK5CYII=");
        private bool allowed;
        public int Opens { get; private set; }

        public int Requests { get; private set; }
        public bool IncludeExtraImage { get; set; }

        public Task RequestAccessAsync(CancellationToken cancellation)
        {
            Requests++;
            return Task.CompletedTask;
        }

        public Task OpenAccessSettingsAsync(CancellationToken cancellation)
        {
            allowed = true;
            return Task.CompletedTask;
        }

        public Task<DeviceMediaCatalog> LoadAsync(CancellationToken cancellation)
        {
            var files = new List<DeviceMediaFile>();
            if (allowed)
            {
                files.Add(Entry("Alpha.png", DeviceMediaKind.Images, "Pictures/First"));
                files.Add(Entry("Beta.png", DeviceMediaKind.Images, "Pictures/Second"));
                files.Add(Entry("Unused.wav", DeviceMediaKind.Audio, "Music"));
                if (IncludeExtraImage) files.Add(Entry("Gamma.png", DeviceMediaKind.Images, "Pictures/Third", ExtraImage));
            }
            return Task.FromResult(new DeviceMediaCatalog(files, !allowed && Requests < 2, !allowed && Requests == 2));
        }

        private DeviceMediaFile Entry(string name, DeviceMediaKind kind, string folder, byte[]? bytes = null) =>
            new(name, new MediaImportFile(name, _ =>
            {
                Opens++;
                return Task.FromResult<Stream>(new MemoryStream(bytes ?? Image));
            }), kind, folder);
    }
}
