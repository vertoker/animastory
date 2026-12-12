using Animastory;

namespace Animastory.Tests;

public class TimelineIndexTests
{
    [Fact]
    public void IndexedQueriesMatchLinearQueriesAcrossMutations()
    {
        var doc = new TimelineDocument();
        var video = new MediaAsset("v.mp4", "v", MediaKind.Video, 3000, true);
        var audio = new MediaAsset("a.wav", "a", MediaKind.Audio, 3000, true);
        var lanes = new[] { doc.Tracks[0], doc.AddTrack(MediaKind.Video), doc.Tracks[1], doc.AddTrack(MediaKind.Audio) };
        var random = new Random(7283);
        for (var n = 0; n < 180; n++)
            foreach (var lane in lanes)
            {
                var clip = doc.Insert(lane.Kind == MediaKind.Video ? video : audio, lane.Id, n * 4000L);
                Assert.True(doc.TrimEnd(clip.Id, n * 4000L + 2000));
            }
        Check();
        var target = doc.Clips[0];
        Assert.True(doc.SetAppearance(target.Id, new ClipAppearance(.5, .2, -.1, .8)));
        Assert.Equal(.5, doc.FindClip(target.Id)!.Visual.Scale);
        Assert.True(doc.Move(target.Id, 2000));
        Assert.Equal(2000, doc.FindClip(target.Id)!.StartMs);
        Assert.True(doc.TrimStart(target.Id, 2500));
        Assert.Equal(2500, doc.FindClip(target.Id)!.StartMs);
        Assert.True(doc.TrimEnd(target.Id, 3500));
        Assert.Equal(3500, doc.FindClip(target.Id)!.EndMs);
        Assert.NotNull(doc.Split(target.Id, 3000));
        Assert.Equal(3000, doc.FindClip(target.Id)!.EndMs);
        var removed = doc.Clips[^1].Id;
        Assert.True(doc.Remove(removed));
        Assert.Null(doc.FindClip(removed));
        Check();
        while (doc.Clips.Count > 0) Assert.True(doc.Remove(doc.Clips[^1].Id));
        Check();

        void Check()
        {
            Assert.Equal(doc.Clips.Select(c => c.EndMs).DefaultIfEmpty().Max(), doc.DurationMs);
            foreach (var clip in doc.Clips) Assert.Equal(clip, doc.FindClip(clip.Id));
            Assert.Null(doc.FindClip(Guid.NewGuid()));
            foreach (var lane in lanes) Assert.Equal(doc.Clips.Any(c => doc.TrackFor(c) == lane.Id), doc.HasClips(lane.Id));
            for (var n = 0; n < 400; n++)
            {
                var start = random.Next(0, 725000);
                var end = start + random.Next(1, 15000);
                foreach (var lane in lanes)
                {
                    var expected = doc.Clips.Where(c => doc.TrackFor(c) == lane.Id && c.StartMs < end && c.EndMs > start).ToArray();
                    Assert.Equal(expected.OrderBy(c => c.StartMs), doc.TrackRange(lane.Id, start, end).ToArray());
                    Assert.Equal(doc.Clips.FirstOrDefault(c => doc.TrackFor(c) == lane.Id && c.StartMs <= start && c.EndMs > start), doc.At(lane.Id, start));
                    Assert.Equal(doc.Clips.Where(c => doc.TrackFor(c) == lane.Id && c.StartMs > start).Select(c => (long?)c.StartMs).Min(), doc.ClipBoundary(start, true, lane.Id));
                    Assert.Equal(doc.Clips.Where(c => doc.TrackFor(c) == lane.Id && c.StartMs < start).Select(c => (long?)c.StartMs).Max(), doc.ClipBoundary(start, false, lane.Id));
                }
                Assert.Equal(doc.Clips.Where(c => c.StartMs > start).Select(c => (long?)c.StartMs).Min(), doc.ClipBoundary(start, true));
                Assert.Equal(doc.Clips.Where(c => c.StartMs < start).Select(c => (long?)c.StartMs).Max(), doc.ClipBoundary(start, false));
            }
            Assert.Empty(doc.TrackRange(lanes[0].Id, 10, 10).ToArray());
        }
    }
}
