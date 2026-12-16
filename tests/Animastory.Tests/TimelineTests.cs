using Animastory;

namespace Animastory.Tests;

public sealed class TimelineTests
{
    [Theory]
    [InlineData(0, "00:00.00")]
    [InlineData(999, "00:00.29")]
    [InlineData(60000, "01:00.00")]
    [InlineData(3600067, "01:00:00.02")]
    public void FramesAreZeroBased(int ms, string expected) => Assert.Equal(expected, TimelineSurface.FormatTime(ms));

    [Fact]
    public void OverwriteSplitsTrimmedSourceAndPreservesOtherTracksAndTransform()
    {
        var doc = new TimelineDocument();
        var asset = new MediaAsset("source.mp4", "Film", MediaKind.Video, 10000, true);
        var raw = doc.Append(asset);
        var extra = doc.Append(asset, doc.AddTrack(MediaKind.Video).Id);
        doc.TrimStart(raw.Id, 500);
        doc.Move(raw.Id, 0);
        doc.SetAppearance(raw.Id, new ClipAppearance(.7, .2, .3, .5));
        var lane = raw.TrackId;
        var insert = doc.Overwrite(asset with { DurationMs = 2000 }, lane, 3000);
        var left = doc.At(lane, 2999)!;
        var right = doc.At(lane, 5000)!;
        Assert.Equal(raw.Id, left.Id);
        Assert.Equal(3000, left.EndMs);
        Assert.Equal(insert, doc.At(lane, 3000));
        Assert.Equal(5500, right.InMs);
        Assert.Equal(9500, right.EndMs);
        Assert.Equal(left.Visual, right.Visual);
        Assert.Equal(extra, doc.FindClip(extra.Id));
        Assert.False(doc.ApplyResize(right, true, 0));
        Assert.True(doc.ApplyResize(right, true, 6000));
        Assert.Equal(6500, doc.FindClip(right.Id)!.InMs);
        Assert.False(doc.ApplyResize(right, false, 8000));
        var replacement = doc.Overwrite(asset, lane, 0);
        Assert.Equal(replacement, doc.At(lane, 0));
        Assert.Equal(2, doc.Clips.Count);
    }

    [Fact]
    public void BothTrimEdgesRecoverOnlyExistingSourceAndStillsCanExtend()
    {
        var doc = new TimelineDocument();
        var a = doc.Append(new MediaAsset("a.wav", "A", MediaKind.Audio, 2000, true));
        doc.TrimEnd(a.Id, 1000);
        doc.TrimStart(a.Id, 300);
        var cut = doc.FindClip(a.Id)!;
        Assert.True(doc.ApplyResize(cut, true, -500));
        Assert.True(doc.ApplyResize(doc.FindClip(a.Id)!, false, 3000));
        Assert.Equal(a, doc.FindClip(a.Id));
        var poster = doc.Append(new MediaAsset("b.png", "B", MediaKind.Video, 2000, false, IsStill: true));
        Assert.True(doc.ApplyResize(poster, false, 9000));
        Assert.Equal(9000, doc.FindClip(poster.Id)!.EndMs);
    }

    [Fact]
    public void CopiedClipPreservesTrimAndAppearanceAndFindsFirstAvailableGap()
    {
        var timeline = new TimelineDocument();
        var asset = new MediaAsset("test.mp4", "Test", MediaKind.Video, 4000, false);
        var original = timeline.Append(asset);
        Assert.True(timeline.SetAppearance(original.Id, new ClipAppearance(.8, .2, -.1, .6)));
        Assert.True(timeline.TrimStart(original.Id, 1000));
        original = timeline.FindClip(original.Id)!;
        var track = timeline.TrackFor(original);
        timeline.Insert(asset, track, 5000);
        var copy = timeline.InsertCopy(original, track, 2000)!;
        Assert.Equal(9000, copy.StartMs);
        Assert.Equal(original.InMs, copy.InMs);
        Assert.Equal(original.LengthMs, copy.LengthMs);
        Assert.Equal(original.Visual, copy.Visual);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Null(timeline.InsertCopy(original, timeline.Tracks[1].Id, 0));
    }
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
            var uniform = new ClipAppearance(.65, .25, -.1, .4);
            Assert.True(timeline.SetAppearance(original.Id, uniform));
            timeline.Save(path);
            Assert.DoesNotContain("scaleY", File.ReadAllText(path));
            Assert.Equal(.65, TimelineDocument.Load(path).FindClip(original.Id)!.Visual.ScaleY);
            var appearance = uniform.WithScale(.65, .35);
            Assert.False(timeline.SetAppearance(original.Id, uniform.WithScale(.65, 5)));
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
    public async Task OverlappingTimelineLinksAndLegacyLinksSurviveReopenAndUnlinkIndependently()
    {
        var directory = Directory.CreateTempSubdirectory();
        var firstClip = Guid.NewGuid();
        var secondClip = Guid.NewGuid();
        string firstLink;
        try
        {
            await using (var project = await ProjectConnection.OpenLocalAsync("overlapping-links", directory.FullName))
            {
                project.Project.Append("A lighthouse by the shore");
                firstLink = project.Project.AttachClip(2, 10, firstClip, "same name.mp4");
                project.Project.AttachClip(4, 12, secondClip, "same name.mp4");
                project.Project.Attach(2, 10, "legacy.mp4");
                project.Project.Edit(0, 0, "New ");
            }
            await using (var reopened = await ProjectConnection.OpenLocalAsync("overlapping-links", directory.FullName))
            {
                var links = reopened.Project.Clips();
                Assert.Equal(3, links.Count);
                Assert.Equal(6, links.Single(link => link.TimelineClipId == firstClip).Start);
                Assert.Equal("lighthouse", links.Single(link => link.TimelineClipId == firstClip).Quote);
                Assert.Equal(8, links.Single(link => link.TimelineClipId == secondClip).Start);
                Assert.Null(links.Single(link => link.Name == "legacy.mp4").TimelineClipId);
                reopened.Project.Detach(firstLink);
            }
            await using var again = await ProjectConnection.OpenLocalAsync("overlapping-links", directory.FullName);
            Assert.Equal(2, again.Project.Clips().Count);
            Assert.Contains(again.Project.Clips(), link => link.TimelineClipId == secondClip);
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
