using AnimaStory;

namespace AnimaStory.Tests;

public sealed class TimelineTests
{
    [Fact]
    public async Task OfflineScriptAndClipLinksReopenWithoutAnyServer()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await using (var project = await ProjectConnection.OpenLocalAsync("offline-edit", directory.FullName))
            {
                project.Project.Append("# Монтаж 🎬\n\n次のカット");
                project.Project.AttachUnique("次のカット", "岸.mp4");
            }
            await using var reopened = await ProjectConnection.OpenLocalAsync("offline-edit", directory.FullName);
            Assert.Equal("# Монтаж 🎬\n\n次のカット", reopened.Project.Script);
            Assert.Equal("次のカット", reopened.Project.Clips().Single().Quote);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void SplitAndTrimKeepTheOriginalSourceTime()
    {
        var timeline = new TimelineDocument();
        var video = timeline.Append(new MediaAsset("video.mp4", "映像.mp4", MediaKind.Video, 4000, true));
        var audio = timeline.Append(new MediaAsset("audio.wav", "Audio.wav", MediaKind.Audio, 5000, true));
        var right = timeline.Split(video.Id, 1250)!;
        Assert.True(timeline.TrimStart(right.Id, 2000));
        Assert.True(timeline.Move(right.Id, 1500));
        Assert.Equal(2250, timeline.At(MediaKind.Video, 1750)!.SourceTime(1750));
        Assert.Equal(audio, timeline.At(MediaKind.Audio, 1750));
        Assert.Null(timeline.At(MediaKind.Video, 1400));
        Assert.False(timeline.Move(right.Id, 1000));
        Assert.Equal(5000, timeline.DurationMs);
    }

    [Fact]
    public void SavedTimelineReopensWithUnicodeAndRelativeMediaNames()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(directory.FullName, "timeline.json");
            var timeline = TimelineDocument.Load(file);
            var clip = timeline.Append(new MediaAsset("source.mp4", "Кадр 🎬.mp4", MediaKind.Video, 4000, true));
            Assert.True(timeline.TrimEnd(clip.Id, 3000));
            timeline.Save(file);
            var reopened = TimelineDocument.Load(file);
            Assert.Equal("Кадр 🎬.mp4", reopened.Clips.Single().Asset.Name);
            Assert.Equal("source.mp4", reopened.Clips.Single().Asset.FileName);
            Assert.Equal(3000, reopened.DurationMs);
        }
        finally { directory.Delete(recursive: true); }
    }
}
