using System.Security.Cryptography;
using System.Text;

namespace Animastory.Tests;

public sealed class WorkspaceStressTests
{
    [Fact]
    public async Task BadMediaDoesNotBlockOtherTransfersAndIsRetried()
    {
        var assets = new[]
        {
            new MediaAsset("bad", "bad.mp4", MediaKind.Video, 1000, false),
            new MediaAsset("good", "good.mp4", MediaKind.Video, 1000, false)
        };
        var attempts = new List<string>();
        var good = false;
        var fail = true;
        Task Exchange(MediaAsset asset)
        {
            attempts.Add(asset.Name);
            if (asset.Name == "bad.mp4" && fail) throw new InvalidDataException("Bad hash");
            if (asset.Name == "good.mp4") good = true;
            return Task.CompletedTask;
        }
        var result = await WorkspaceTimeline.TransferBatchAsync(assets, Exchange, CancellationToken.None);
        Assert.True(good);
        Assert.Equal(1, result.Count);
        Assert.Contains("bad.mp4", result.First);
        fail = false;
        result = await WorkspaceTimeline.TransferBatchAsync(assets.Take(1), Exchange, CancellationToken.None);
        Assert.Equal(0, result.Count);
        Assert.Equal(new[] { "bad.mp4", "good.mp4", "bad.mp4" }, attempts);
    }

    [Fact]
    public async Task NetworkOutageStopsBatchPromptlyAndCancellationPropagates()
    {
        var assets = Enumerable.Range(0, 500)
            .Select(index => new MediaAsset(index.ToString(), index.ToString(), MediaKind.Video, 1000, false));
        var attempts = 0;
        var result = await WorkspaceTimeline.TransferBatchAsync(assets, _ =>
        {
            attempts++;
            throw new HttpRequestException("offline");
        }, CancellationToken.None);
        Assert.Equal(1, attempts);
        Assert.Equal(1, result.Count);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WorkspaceTimeline.TransferBatchAsync(assets, _ => Task.CompletedTask, cancelled.Token));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task SharedServerErrorsStopBatch(int status)
    {
        var assets = Enumerable.Range(0, 3)
            .Select(index => new MediaAsset(index.ToString(), index.ToString(), MediaKind.Video, 1000, false));
        var attempts = 0;
        var result = await WorkspaceTimeline.TransferBatchAsync(assets, _ =>
        {
            attempts++;
            throw new HttpRequestException("server", null, (System.Net.HttpStatusCode)status);
        }, CancellationToken.None);
        Assert.Equal(1, attempts);
        Assert.Equal(1, result.Count);
    }

    [Fact]
    public async Task HundredsOfEditsAndMediaSurviveReopening()
    {
        var root = Directory.CreateTempSubdirectory("animastory-stress-");
        try
        {
            var expectedText = new StringBuilder();
            var bytes = new byte[8 * 1024 * 1024];
            new Random(5821).NextBytes(bytes);
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Guid firstClip;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await using (var project = await ProjectConnection.OpenLocalAsync("stress", root.FullName, timeout.Token))
            {
                var timeline = project.Timeline!;
                for (var index = 0; index < 500; index++)
                {
                    var text = $"Сцена {index} 🎬\n";
                    project.Project.Append(text);
                    expectedText.Append(text);
                }

                await using var input = new MemoryStream(bytes, writable: false);
                var first = await timeline.ImportAsync(input, "カット.mp4",
                    (_, _) => Task.FromResult(new MediaInfo(MediaKind.Video, 1000, true)), timeout.Token);
                firstClip = first.Id;
                Assert.Equal(hash, first.Asset.Sha256);
                var videoTrack = await timeline.EditAsync(document => document.AddTrack(MediaKind.Video));
                var audioTrack = await timeline.EditAsync(document => document.AddTrack(MediaKind.Audio));
                var audio = new MediaAsset("voice.wav", "Голос.wav", MediaKind.Audio, 1000, true);
                for (var index = 0; index < 100; index++)
                {
                    await timeline.EditAsync(document => document.Insert(first.Asset, videoTrack.Id, index * 1000));
                    await timeline.EditAsync(document => document.Insert(audio, audioTrack.Id, index * 1000));
                }

                Assert.False(await timeline.EditAsync(document => document.Move(firstClip, -1)));
                Assert.False(await timeline.EditAsync(document => document.Move(firstClip, 0, audioTrack.Id)));
                Assert.Equal(201, timeline.Snapshot().Clips.Count);
                await project.Shared.FlushAsync();
            }

            await using var reopened = await ProjectConnection.OpenLocalAsync("stress", root.FullName, timeout.Token);
            Assert.Equal(expectedText.ToString(), reopened.Project.Script);
            Assert.Equal(201, reopened.Timeline!.Snapshot().Clips.Count);
            var restored = reopened.Timeline.Snapshot().Clips.Single(clip => clip.Id == firstClip);
            Assert.True(reopened.Timeline.HasAsset(restored.Asset));
            await using var saved = File.OpenRead(reopened.Timeline.AssetPath(restored.Asset));
            Assert.Equal(hash, Convert.ToHexStringLower(await SHA256.HashDataAsync(saved, timeout.Token)));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task CancelledImportLeavesNoClipOrStagedMedia()
    {
        var root = Directory.CreateTempSubdirectory("animastory-cancel-");
        try
        {
            await using var project = await ProjectConnection.OpenLocalAsync("cancel", root.FullName);
            using var cancellation = new CancellationTokenSource();
            await using var input = new MemoryStream(new byte[1024]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => project.Timeline!.ImportAsync(
                input, "cancel.mp4", (_, token) =>
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                    return Task.FromResult(new MediaInfo(MediaKind.Video, 1000, false));
                }, cancellation.Token));
            Assert.Empty(project.Timeline!.Snapshot().Clips);
            Assert.Empty(Directory.GetFiles(Path.Combine(root.FullName, "editing", "media")));
        }
        finally { root.Delete(recursive: true); }
    }
}
