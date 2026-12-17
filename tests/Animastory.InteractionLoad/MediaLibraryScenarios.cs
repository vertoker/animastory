using Animastory;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Input;
using Avalonia.Platform.Storage;

internal static partial class Scenarios
{
    public static void MediaLibrarySearchAndSort()
    {
        var open = ProjectConnection.OpenLocalAsync("media-library", Path.Combine(Harness.Directory, "media-library"));
        Harness.Wait(open);
        var connection = open.Result;
        var workspace = connection.Timeline!;
        var create = workspace.EditAsync(doc =>
        {
            doc.Append(new MediaAsset("a.mp4", "Zebra", MediaKind.Video, 4000, false));
            doc.Append(new MediaAsset("b.wav", "Alpha", MediaKind.Audio, 5000, true));
            return true;
        }).AsTask();
        Harness.Wait(create);
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Library, 600, 500);
        try
        {
            editor.SetWorkspace(workspace);
            window.UpdateLayout(); Harness.Pump();
            var search = editor.Library.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Search media");
            var list = editor.Library.GetVisualDescendants().OfType<ListBox>().Single();
            var sort = editor.Library.GetVisualDescendants().OfType<ComboBox>().Single();
            Harness.Check(list.ItemCount == 2 && list.Items[0]!.ToString() == "Alpha", "Media should start sorted by name.");
            sort.SelectedIndex = 1;
            Harness.Check(list.Items[0]!.ToString() == "Zebra", "Duration sort should put the shorter source first.");
            search.Text = "zEb"; Harness.Pump();
            Harness.Check(list.ItemCount == 1 && list.Items[0]!.ToString() == "Zebra", "Search must ignore case.");
            search.Text = "missing"; Harness.Pump();
            Harness.Check(list.ItemCount == 0, "Search must hide nonmatching sources.");
            Harness.Check(editor.Position == 0, "Browsing media must not seek the timeline.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
    }
    public static void MediaLibraryDropFiles()
    {
        var root = Path.Combine(Harness.Directory, "media-drop");
        var open = ProjectConnection.OpenLocalAsync("media-drop", root);
        Harness.Wait(open);
        var connection = open.Result;
        var editor = new TimelineEditor(new FakeBackend(), false);
        var window = Harness.Show(editor.Library, 600, 500);
        try
        {
            editor.SetWorkspace(connection.Timeline!);
            var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAGElEQVR4nGP8z0AaYCJRPcOoBmIAyaEEAMeRAREzvAXuAAAAAElFTkSuQmCC");
            var first = Path.Combine(Harness.Directory, "drop-one.png");
            var second = Path.Combine(Harness.Directory, "drop-two.png");
            File.WriteAllBytes(first, bytes); File.WriteAllBytes(second, bytes);
            var readFirst = window.StorageProvider.TryGetFileFromPathAsync(new Uri(first));
            var readSecond = window.StorageProvider.TryGetFileFromPathAsync(new Uri(second));
            Harness.Wait(readFirst); Harness.Wait(readSecond);
            using var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(readFirst.Result!));
            transfer.Add(DataTransferItem.CreateFile(readSecond.Result!));
            var over = new DragEventArgs(DragDrop.DragOverEvent, transfer, editor.Library, new Point(4, 4), KeyModifiers.None);
            editor.Library.RaiseEvent(over);
            Harness.Check(over.DragEffects == DragDropEffects.Copy, "The media library must accept file drops.");
            var drop = new DragEventArgs(DragDrop.DropEvent, transfer, editor.Library, new Point(4, 4), KeyModifiers.None);
            editor.Library.RaiseEvent(drop);
            var timeline = connection.Timeline!;
            var list = editor.Library.GetVisualDescendants().OfType<ListBox>().Single();
            WaitUntil(() => list.ItemCount == 1);
            var asset = timeline.Assets().Single();
            Harness.Check(asset.IsStill && timeline.HasAsset(asset), "Identical dropped files must share one source in the catalog.");
            Harness.Check(timeline.Snapshot().Clips.Count == 0 && editor.Position == 0,
                "Dropping files into the library must not place them on the timeline.");
            Harness.Wait(editor.PlaceAssetAsync(asset, TimelineDocument.MainVideo.Id, 1000));
            Harness.Check(timeline.Snapshot().Clips.Single().StartMs == 1000,
                "A catalog-only import must remain available for explicit placement.");
        }
        finally { window.Close(); editor.Dispose(); Harness.Wait(connection.DisposeAsync().AsTask()); }
    }
}
