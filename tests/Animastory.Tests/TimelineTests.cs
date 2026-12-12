using Animastory;

namespace Animastory.Tests;

public sealed class TimelineTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(399999L)]
    [InlineData(400000L)]
    [InlineData(400001L)]
    [InlineData(500000L)]
    [InlineData(3600000L)]
    [InlineData(604800000L)]
    [InlineData(604800000000L)]
    [InlineData(long.MaxValue)]
    public void TimelineScaleStaysPositiveForLongProjects(long duration)
    {
        var scale = TimelineEditor.TimelineScale(.08, duration);
        Assert.True(double.IsFinite(scale) && scale > 0);
        Assert.True(duration * scale <= 400000.000001);
    }

    [Fact]
    public void OneHourTimelineUsesFractionalScale()
    {
        Assert.Equal(400000d / 3600000, TimelineEditor.TimelineScale(.64, 3600000));
    }

    [Fact]
    public void ClipAppearanceSurvivesSplitAndReopen()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "timeline.json");
            var timeline = new TimelineDocument();
            var original = timeline.Append(new MediaAsset("picture.mp4", "Picture", MediaKind.Video, 4000, false));
            var voice = timeline.Append(new MediaAsset("voice.wav", "Voice", MediaKind.Audio, 4000, true));
            var appearance = new ClipAppearance(.65, .25, -.1, .4);
            Assert.Equal(ClipAppearance.Default, original.Visual);
            Assert.False(timeline.SetAppearance(voice.Id, appearance));
            Assert.False(timeline.SetAppearance(original.Id, appearance with { Opacity = 1.5 }));
            Assert.True(timeline.SetAppearance(original.Id, appearance));
            var split = timeline.Split(original.Id, 1250)!;
            Assert.Equal(appearance, split.Visual);
            timeline.Save(path);
            var reopened = TimelineDocument.Load(path);
            Assert.All(reopened.Clips.Where(clip => clip.Asset.Kind == MediaKind.Video), clip => Assert.Equal(appearance, clip.Visual));
            Assert.True(reopened.SetAppearance(split.Id, ClipAppearance.Default));
            Assert.Null(reopened.Clips.Single(clip => clip.Id == split.Id).Appearance);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OverlappingTracksKeepTheirTimingAndClipNavigationUsesStartPoints()
    {
        var timeline = new TimelineDocument();
        var asset = new MediaAsset("source.mp4", "Кадр.mp4", MediaKind.Video, 4000, true);
        var first = timeline.Append(asset);
        var overlay = timeline.AddTrack(MediaKind.Video);
        var second = timeline.Insert(asset, overlay.Id, 1250);
        Assert.Equal(second, timeline.At(MediaKind.Video, 1750));
        Assert.Equal(first, timeline.At(MediaKind.Video, 1000));
        Assert.Equal(1250, timeline.ClipBoundary(2000, forward: false));
        Assert.Equal(1250, timeline.ClipBoundary(0, forward: true));
        Assert.Equal(0, timeline.ClipBoundary(1250, forward: false));
        Assert.Null(timeline.ClipBoundary(1250, forward: true));
        Assert.Equal(0, timeline.ClipBoundary(2000, forward: false, timeline.TrackFor(first)));
        Assert.Null(timeline.ClipBoundary(0, forward: true, timeline.TrackFor(first)));
        Assert.Equal(1250, timeline.ClipBoundary(0, forward: true, overlay.Id));
        Assert.False(timeline.Move(second.Id, 1500, timeline.TrackFor(first)));
        Assert.Equal(overlay.Id, timeline.Split(second.Id, 2000)!.TrackId);
    }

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
