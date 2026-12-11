namespace AnimaStory.Tests;

public sealed class ProjectTimelineTests
{
    [Fact]
    public async Task LegacyTimelineAndSourceAreMigratedAndRemovalSurvivesReopening()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var edit = Directory.CreateDirectory(Path.Combine(root.FullName, "editing"));
            var media = edit.CreateSubdirectory("media");
            await File.WriteAllBytesAsync(Path.Combine(media.FullName, "local.mp4"), [1, 2, 3, 4]);
            var old = new TimelineDocument();
            var clip = old.Append(new MediaAsset("local.mp4", "Сцена.mp4", MediaKind.Video, 4000, true));
            old.Save(Path.Combine(edit.FullName, "timeline.json"));
            await using (var project = await ProjectConnection.OpenLocalAsync("legacy", root.FullName))
            {
                var asset = Assert.Single(project.Timeline!.Assets());
                Assert.Equal("9f64a747e1b97f131fabb6b447296c9b6f0201e79fb3c5356e6c77e89b6a806a", asset.Sha256);
                Assert.True(project.Timeline.HasAsset(asset));
                Assert.True(await project.Timeline.EditAsync(timeline => timeline.Remove(clip.Id)));
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("legacy", root.FullName);
            Assert.Empty(reopened.Timeline!.Snapshot().Clips);
            Assert.True(reopened.Timeline.HasAsset(Assert.Single(reopened.Timeline.Assets())));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task TwoOfflineInsertsConvergeAndRemovalWinsOverAConcurrentTrim()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await using var first = await ProjectConnection.OpenLocalAsync("edit", Path.Combine(root.FullName, "one"));
            await using var second = await ProjectConnection.OpenLocalAsync("edit", Path.Combine(root.FullName, "two"));
            var one = first.Timeline!;
            var two = second.Timeline!;
            var a = await one.EditAsync(timeline => timeline.Append(new MediaAsset("one.mp4", "One", MediaKind.Video, 3000, false)));
            var b = await two.EditAsync(timeline => timeline.Append(new MediaAsset("two.mp4", "Two", MediaKind.Video, 2000, false)));
            Exchange(first, second);
            var clips = one.Snapshot().Clips.ToArray();
            Assert.Equal(clips, two.Snapshot().Clips.ToArray());
            Assert.Equal(0, clips[0].StartMs);
            Assert.Equal(clips[0].EndMs, clips[1].StartMs);
            Assert.Equal(5000, clips[1].EndMs);
            Assert.True(await one.EditAsync(timeline => timeline.Remove(a.Id)));
            var remoteA = two.Snapshot().Clips.Single(clip => clip.Id == a.Id);
            Assert.True(await two.EditAsync(timeline => timeline.TrimEnd(a.Id, remoteA.StartMs + 1000)));
            Exchange(first, second);
            Assert.Equal(b.Id, Assert.Single(one.Snapshot().Clips).Id);
            Assert.Equal(one.Snapshot().Clips.ToArray(), two.Snapshot().Clips.ToArray());
        }
        finally { root.Delete(recursive: true); }
    }

    private static void Exchange(ProjectConnection first, ProjectConnection second)
    {
        var a = first.Shared.Crdt;
        var b = second.Shared.Crdt;
        var fromA = a.EncodeStateAsUpdate(b.GetStateVector());
        var fromB = b.EncodeStateAsUpdate(a.GetStateVector());
        a.ApplyUpdate(fromB);
        b.ApplyUpdate(fromA);
    }
}
