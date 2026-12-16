using System.Reflection;
using System.Text.Json;
using Animastory;
using Bit.Bcrdt;

internal static partial class Scenarios
{
    public static void ProjectSaving()
    {
        var id = "saving-" + Guid.NewGuid().ToString("N")[..8];
        var cache = Path.Combine(AppData.Root, "workspaces", id);
        var folderPath = Path.Combine(Harness.Directory, "linked-project");
        var missingPath = Path.Combine(Harness.Directory, "temporarily-unavailable");
        Directory.CreateDirectory(folderPath);
        var settings = AppSettings.Load(Path.Combine(Harness.Directory, "saving-settings.json"));
        settings.AutosaveMode = "Manual";
        settings.BackupsEnabled = false;
        var network = new BcrdtInMemoryNetwork();
        var factory = new SavingTransportFactory(network);
        var openReplica = typeof(ProjectConnection).GetMethod("OpenReplicaAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Task<ProjectConnection> OpenSynced(string projectId, string path, CancellationToken cancellation) =>
            (Task<ProjectConnection>)openReplica.Invoke(null, [projectId, factory, path, cancellation, null, null, null])!;
        var editor = new EditorView(new FakeBackend(), settings, openLocalProject: OpenSynced);
        var window = Harness.Show(editor);
        ProjectConnection? networkPeer = null;
        try
        {
            var getFolder = window.StorageProvider.TryGetFolderFromPathAsync(new Uri(folderPath));
            Harness.Wait(getFolder);
            using var folder = getFolder.Result ?? throw new InvalidOperationException("Headless storage provider cannot access test folder.");
            var locate = WorkspaceFolders.LocateAsync(folder, null);
            Harness.Wait(locate);
            WorkspaceFolders.Remember(cache, locate.Result);
            Harness.Wait(editor.OpenFromProjectsAsync(id));
            WaitFor(() => network.MemberCount(id) == 1, "Editor did not connect to the sync network.");
            var peerTask = OpenSynced(id, Path.Combine(Harness.Directory, "network-peer"), CancellationToken.None);
            Harness.Wait(peerTask);
            networkPeer = peerTask.Result;
            WaitFor(() => network.MemberCount(id) == 2, "Peer did not connect to the sync network.");

            Harness.Wait(editor.SetProjectDetailsAsync(id, "Manual name", false));
            var projection = Path.Combine(cache, "editing", "timeline.json");
            var model = ((ProjectConnection)typeof(EditorView).GetField("connection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!).Timeline!;
            var added = model.EditAsync(doc => doc.AddTrack(MediaKind.Video)).AsTask();
            Harness.Wait(added);
            Harness.Pump();
            Harness.Check(editor.HasUnsavedChanges, "Metadata edit must make the editor dirty.");
            Harness.RunFor(1200);
            Harness.Check(!File.Exists(Path.Combine(folderPath, "metadata.json")), "Manual mode must not export on timer.");
            Harness.Check(!File.Exists(projection) || !TimelineDocument.Load(projection).Tracks.Any(t => t.Id == added.Result.Id),
                "Manual mode must not regenerate the local timeline JSON on every edit.");

            settings.AutosaveMode = "Timed";
            settings.AutosaveMinutes = 0; // Test-only immediate interval; user-facing settings start at one minute.
            WaitFor(() => File.Exists(Path.Combine(folderPath, "metadata.json")) && !editor.HasUnsavedChanges,
                "Timed autosave did not export metadata and clear dirty state.");
            CheckName("Manual name");
            Harness.Check(TimelineDocument.Load(projection).Tracks.Any(t => t.Id == added.Result.Id),
                "Timed checkpoints must include the edited timeline projection.");

            settings.AutosaveMode = "After each action";
            Harness.Wait(editor.SetProjectDetailsAsync(id, "After action", false));
            WaitFor(() => ReadName() == "After action" && !editor.HasUnsavedChanges,
                "After-action autosave did not export metadata.");

            settings.AutosaveMode = "Manual";
            Harness.Wait(editor.SetProjectDetailsAsync(id, "Shortcut", false));
            var save = typeof(EditorView).GetMethod("SaveProjectFromShortcutAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Harness.Wait((Task)save.Invoke(editor, null)!);
            CheckName("Shortcut");
            Harness.Check(!editor.HasUnsavedChanges, "Successful explicit save should clear dirty state.");

            Directory.Move(folderPath, missingPath);
            Harness.Wait(editor.SetProjectDetailsAsync(id, "Before close", false));
            Harness.Wait((Task)save.Invoke(editor, null)!);
            Harness.Check(editor.HasUnsavedChanges, "Failed explicit folder save must stay dirty.");
            var failedClose = editor.TryCloseProjectAsync();
            Harness.Wait(failedClose);
            Harness.Check(!failedClose.Result && editor.HasOpenProject && editor.HasUnsavedChanges,
                "A failed close must keep the dirty project open for retry.");
            WaitFor(() => network.MemberCount(id) == 2, "Failed close must restore synchronization.");
            networkPeer.Project.Append("Remote after failed close");
            WaitFor(() => editor.HasUnsavedChanges &&
                ((ProjectConnection)typeof(EditorView).GetField("connection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!).Shared.Text("script").ToString()!.Contains("Remote after failed close"),
                "Restored synchronization must receive peer changes.");
            var progress = typeof(EditorView).GetField("saveProgress", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            var changedField = progress.GetType().GetField("Changed")!;
            var beforeRetry = (long)changedField.GetValue(progress)!;
            var openConnection = (ProjectConnection)progress.GetType().GetField("Connection")!.GetValue(progress)!;
            openConnection.Project.Append("Still observing after failed close");
            Harness.Check((long)changedField.GetValue(progress)! > beforeRetry,
                "A failed close must leave the document update observer attached.");
            Directory.Move(missingPath, folderPath);
            var writer = (SemaphoreSlim)typeof(EditorView).GetField("folderWriter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            Harness.Wait(writer.WaitAsync());
            Task<bool> close;
            try
            {
                close = editor.TryCloseProjectAsync();
                var busy = progress.GetType().GetField("Busy")!;
                WaitFor(() => (bool)busy.GetValue(progress)!, "Close did not start its checkpoint.");
                Harness.Check(network.MemberCount(id) == 1, "Close must stop receiving before folder export.");
                networkPeer.Project.Append("Remote after disconnect");
                Harness.RunFor(200);
                Harness.Check(!openConnection.Shared.Text("script").ToString()!.Contains("Remote after disconnect"),
                    "A disconnected closing replica must not apply later peer updates.");
                Harness.Wait(editor.SetProjectDetailsAsync(id, "On close", false));
                var connection = (ProjectConnection)progress.GetType().GetField("Connection")!.GetValue(progress)!;
                var peerOpen = ProjectConnection.OpenLocalAsync(id, Path.Combine(Harness.Directory, "peer"));
                Harness.Wait(peerOpen);
                var peer = peerOpen.Result;
                try
                {
                    peer.Shared.Crdt.ApplyUpdate(connection.Shared.Crdt.EncodeStateAsUpdate());
                    peer.Project.Append("Remote update during export");
                    connection.Shared.Crdt.ApplyUpdate(peer.Shared.Crdt.EncodeStateAsUpdate(connection.Shared.Crdt.GetStateVector()));
                }
                finally { Harness.Wait(peer.DisposeAsync().AsTask()); }
            }
            finally { writer.Release(); }
            Harness.Wait(close);
            Harness.Check(close.Result && !editor.HasOpenProject, "Close should succeed once folder access returns.");
            var changed = (long)progress.GetType().GetField("MetadataChanged")!.GetValue(progress)!;
            var saved = (long)progress.GetType().GetField("MetadataSaved")!.GetValue(progress)!;
            Harness.Check(saved == changed, "Close must recheck metadata revisions that arrive during an export.");
            var documentChanged = (long)progress.GetType().GetField("Changed")!.GetValue(progress)!;
            var documentSaved = (long)progress.GetType().GetField("Local")!.GetValue(progress)!;
            Harness.Check(documentSaved == documentChanged, "Close must recheck remote revisions that arrive during an export.");
            Harness.Check(File.ReadAllText(Path.Combine(folderPath, "script.md")).Contains("Remote update during export"),
                "The linked folder must contain the remote update received during close.");
            CheckName("On close");
            var exported = File.ReadAllText(Path.Combine(folderPath, "script.md"));
            Harness.Check(exported.Contains("Remote after failed close") && !exported.Contains("Remote after disconnect"),
                "The final export must include received peer changes and exclude changes after disconnect.");
        }
        finally
        {
            if (Directory.Exists(missingPath) && !Directory.Exists(folderPath)) Directory.Move(missingPath, folderPath);
            Harness.Wait(editor.CloseProjectAsync());
            if (networkPeer is not null) Harness.Wait(networkPeer.DisposeAsync().AsTask());
            window.Close();
        }
        return;

        string? ReadName()
        {
            var path = Path.Combine(folderPath, "metadata.json");
            if (!File.Exists(path)) return null;
            try { return JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("name").GetString(); }
            catch (Exception error) when (error is IOException or JsonException) { return null; }
        }
        void CheckName(string expected) => Harness.Check(ReadName() == expected, "Linked project metadata was not saved: " + expected);
        static void WaitFor(Func<bool> condition, string message)
        {
            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (!condition() && DateTime.UtcNow < deadline) Harness.RunFor(100);
            Harness.Check(condition(), message);
        }
    }
}


internal sealed class SavingTransportFactory(BcrdtInMemoryNetwork network) : IBcrdtTransportFactory
{
    public IBcrdtTransport Create(string documentId) => network.CreateTransport(documentId);
}
