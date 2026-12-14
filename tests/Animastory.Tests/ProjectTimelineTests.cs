namespace Animastory.Tests;

public sealed class ProjectTimelineTests
{
    [Fact]
    public async Task RemovingMainAndAdditionalTracksPersistsAcrossExchangeAndReopen()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "one");
            var video = new MediaAsset("clip.mp4", "Video", MediaKind.Video, 4000, false);
            await using (var first = await ProjectConnection.OpenLocalAsync("layers", path))
            await using (var second = await ProjectConnection.OpenLocalAsync("layers", Path.Combine(root.FullName, "two")))
            {
                var one = first.Timeline!;
                var other = await one.EditAsync(d =>
                {
                    d.Append(video);
                    return d.AddTrack(MediaKind.Video);
                });
                Exchange(first, second);
                await second.Timeline!.EditAsync(d => d.Append(video, other.Id));
                Assert.True(await one.EditAsync(d => d.RemoveTrack(TimelineDocument.MainVideo.Id) && d.RemoveTrack(other.Id)));
                Exchange(first, second);
                foreach (var session in new[] { first, second })
                {
                    var state = session.Timeline!.Snapshot();
                    Assert.Empty(state.Clips);
                    Assert.Equal(MediaKind.Audio, Assert.Single(state.Tracks).Kind);
                }
                var file = Path.Combine(root.FullName, "snapshot.json");
                one.Snapshot().Save(file);
                Assert.Equal(MediaKind.Audio, Assert.Single(TimelineDocument.Load(file).Tracks).Kind);
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("layers", path);
            Assert.Single(reopened.Timeline!.Snapshot().Tracks);
            var replacement = await reopened.Timeline.EditAsync(d => d.Append(video));
            Assert.NotEqual(TimelineDocument.MainVideo.Id, replacement.TrackId);
            Assert.Equal(replacement, Assert.Single(reopened.Timeline.Snapshot().Clips));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task HiddenAndMutedTracksSurviveSnapshotsExchangeAndReopening()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "one");
            Guid upper;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using (var first = await ProjectConnection.OpenLocalAsync("layers", path, timeout.Token))
            await using (var other = await ProjectConnection.OpenLocalAsync("layers", Path.Combine(root.FullName, "two"), timeout.Token))
            {
                var one = first.Timeline!;
                var two = other.Timeline!;
                upper = await one.EditAsync(doc =>
                {
                    var video = new MediaAsset("clip.mp4", "Video", MediaKind.Video, 4000, false);
                    doc.Append(video);
                    doc.Append(new MediaAsset("voice.wav", "Voice", MediaKind.Audio, 4000, true));
                    var layer = doc.AddTrack(MediaKind.Video);
                    doc.Append(video, layer.Id);
                    return layer.Id;
                });
                Exchange(first, other);
                var videoId = TimelineDocument.MainVideo.Id;
                var audioId = TimelineDocument.MainAudio.Id;
                Assert.True(await one.EditAsync(doc => doc.SetDisabled(upper, true)));
                Assert.True(await two.EditAsync(doc => doc.SetDisabled(audioId, true)));
                Exchange(first, other);
                var snapshot = one.Snapshot();
                Assert.Equal(snapshot.Tracks.ToArray(), two.Snapshot().Tracks.ToArray());
                Assert.Equal(videoId, snapshot.At(MediaKind.Video, 100)!.TrackId);
                Assert.Null(snapshot.At(MediaKind.Audio, 100));
                Assert.NotNull(snapshot.At(audioId, 100));
                Assert.True(await one.EditAsync(doc => doc.SetDisabled(videoId, true)));
                var file = Path.Combine(root.FullName, "timeline.json");
                one.Snapshot().Save(file);
                var saved = TimelineDocument.Load(file);
                Assert.All(saved.Tracks, t => Assert.True(t.Disabled));
                Assert.Null(saved.At(MediaKind.Video, 100));
                Assert.Equal(3, saved.Clips.Count);
                Assert.True(await one.EditAsync(doc => doc.SetDisabled(videoId, false)));
                Exchange(first, other);
                Assert.Equal(videoId, two.Snapshot().At(MediaKind.Video, 100)!.TrackId);
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("layers", path, timeout.Token);
            var result = reopened.Timeline!.Snapshot();
            Assert.True(result.Tracks.Single(t => t.Id == upper).Disabled);
            Assert.False(result.Tracks[0].Disabled);
            Assert.True(result.Tracks[1].Disabled);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task NarrationImportUsesFreeAudioTrackAtRequestedPosition()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await using var project = await ProjectConnection.OpenLocalAsync("narration", root.FullName);
            var timeline = project.Timeline!;
            var existing = await timeline.EditAsync(doc => doc.Insert(
                new MediaAsset("existing.wav", "Existing", MediaKind.Audio, 3000, true), doc.Tracks[1].Id, 1000));
            using var input = new MemoryStream([1, 2, 3]);
            var narration = await timeline.ImportAsync(input, "Narration.wav",
                (_, _) => Task.FromResult(new MediaInfo(MediaKind.Audio, 2000, true)), CancellationToken.None,
                start: 2000, freeAudioTrack: true);
            var snapshot = timeline.Snapshot();
            Assert.Equal(2000, narration.StartMs);
            Assert.NotEqual(snapshot.TrackFor(existing), snapshot.TrackFor(narration));
            Assert.Contains(timeline.Assets(), asset => asset.Sha256 == narration.Asset.Sha256);
            Assert.True(timeline.HasAsset(narration.Asset));
            Assert.Equal(1000, snapshot.FindClip(existing.Id)!.StartMs);
        }
        finally { root.Delete(recursive: true); }
    }
    [Fact]
    public async Task LegacyTimelineAndSourceAreMigratedAndRemovalSurvivesReopening()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var edit = Directory.CreateDirectory(Path.Combine(root.FullName, "editing"));
            var media = edit.CreateSubdirectory("media");
            await File.WriteAllBytesAsync(Path.Combine(media.FullName, "local.mp4"), [1, 2, 3, 4]);
            var legacyClip = Guid.NewGuid();
            await File.WriteAllTextAsync(Path.Combine(edit.FullName, "timeline.json"), $$"""
                { "version": 1, "clips": [{
                  "id": "{{legacyClip}}", "asset": { "fileName": "local.mp4", "name": "Сцена.mp4",
                  "kind": "video", "durationMs": 4000, "hasAudio": true }, "startMs": 0, "inMs": 0, "lengthMs": 4000
                }] }
                """);
            await using (var project = await ProjectConnection.OpenLocalAsync("legacy", root.FullName))
            {
                var asset = Assert.Single(project.Timeline!.Assets());
                Assert.Equal("9f64a747e1b97f131fabb6b447296c9b6f0201e79fb3c5356e6c77e89b6a806a", asset.Sha256);
                Assert.True(project.Timeline.HasAsset(asset));
                Assert.Equal(Guid.Empty, Assert.Single(project.Timeline.Snapshot().Clips).TrackId);
                Assert.True(await project.Timeline.EditAsync(timeline => timeline.Remove(legacyClip)));
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("legacy", root.FullName);
            Assert.Empty(reopened.Timeline!.Snapshot().Clips);
            Assert.True(reopened.Timeline.HasAsset(Assert.Single(reopened.Timeline.Assets())));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task ConcurrentLayersConvergeAndEmptyTracksSurviveReopening()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var onePath = Path.Combine(root.FullName, "one");
            Guid empty;
            using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                await using var first = await ProjectConnection.OpenLocalAsync("layers", onePath, cancellation.Token);
                await using var other = await ProjectConnection.OpenLocalAsync("layers", Path.Combine(root.FullName, "two"), cancellation.Token);
                var one = first.Timeline!;
                var two = other.Timeline!;
                var asset = new MediaAsset("voice.wav", "声.wav", MediaKind.Audio, 2000, true);
                await one.EditAsync(timeline => timeline.Insert(asset, timeline.AddTrack(MediaKind.Audio).Id, 100));
                await two.EditAsync(timeline => timeline.Insert(asset, timeline.AddTrack(MediaKind.Audio).Id, 100));
                empty = (await one.EditAsync(timeline => timeline.AddTrack(MediaKind.Video))).Id;
                Exchange(first, other);

                var snapshot = one.Snapshot();
                Assert.Equal(snapshot.Tracks.ToArray(), two.Snapshot().Tracks.ToArray());
                Assert.Equal(2, snapshot.Clips.Select(clip => clip.TrackId).Distinct().Count());
                Assert.All(snapshot.Clips, clip => Assert.Equal(100, clip.StartMs));
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("layers", onePath);
            Assert.Contains(reopened.Timeline!.Snapshot().Tracks, track => track.Id == empty);
            Assert.Equal(2, reopened.Timeline.Snapshot().Clips.Count);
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
