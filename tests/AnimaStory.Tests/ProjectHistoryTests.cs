namespace AnimaStory.Tests;

public sealed class ProjectHistoryTests
{
    [Fact]
    public async Task HistoryPersistsAuthorsAndConvergesAcrossIndependentOfflineEdits()
    {
        var root = Directory.CreateTempSubdirectory();
        var firstDirectory = Path.Combine(root.FullName, "first");
        var secondDirectory = Path.Combine(root.FullName, "second");
        try
        {
            await using (var first = await ProjectConnection.OpenLocalAsync("history", firstDirectory))
            await using (var second = await ProjectConnection.OpenLocalAsync("history", secondDirectory))
            {
                await first.Session.SetActorAsync(new ProjectActor("one", "Лена", "Windows"));
                await second.Session.SetActorAsync(new ProjectActor("two", "光", "Android"));
                first.Project.Append("Scene one");
                first.Project.AttachUnique("Scene", "Кадр.png");
                await second.Timeline!.EditAsync(timeline => timeline.Append(new MediaAsset("sample.wav", "音声.wav", MediaKind.Audio, 2000, true)),
                    description: "Placed clip");
                var a = first.Shared.Crdt;
                var b = second.Shared.Crdt;
                var fromA = a.EncodeStateAsUpdate(b.GetStateVector());
                var fromB = b.EncodeStateAsUpdate(a.GetStateVector());
                a.ApplyUpdate(fromB);
                b.ApplyUpdate(fromA);
                b.ApplyUpdate(fromA);
                Assert.Equal(first.Session.Actions.ToArray(), second.Session.Actions.ToArray());
                Assert.Equal(3, second.Session.Actions.Count);
                var append = first.Session.Actions.Single(entry => entry.Action == "Appended to script");
                var link = first.Session.Actions.Single(entry => entry.Action == "Linked clip to script");
                var placed = first.Session.Actions.Single(entry => entry.Action == "Placed clip");
                Assert.Equal(append.Id.ToString("N"), link.ParentIds);
                Assert.Equal("", placed.ParentIds);
                second.Project.Append("Joined edits");
                var merge = second.Session.Actions.First(entry => entry.Id != append.Id && entry.Id != link.Id && entry.Id != placed.Id);
                Assert.Equal(new[] { link.Id.ToString("N"), placed.Id.ToString("N") }.Order(),
                    merge.ParentIds!.Split(',').Order());
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("history", secondDirectory);
            Assert.Equal(new[] { "one", "two" }, reopened.Session.KnownParticipants.Select(person => person.Id).Order());
            Assert.Contains(reopened.Session.Actions, entry => entry is { Actor.Name: "Лена", Action: "Linked clip to script", Detail: "Кадр.png" });
            Assert.Contains(reopened.Session.Actions, entry => entry is { Actor.Name: "光", Action: "Placed clip", Detail: "音声.wav" });
        }
        finally { root.Delete(recursive: true); }
    }
}
