using System.Diagnostics;
using Animastory;

foreach (var count in new[] { 360, 6000 })
{
    var document = new TimelineDocument();
    var asset = new MediaAsset("bench.mp4", "benchmark", MediaKind.Video, 2000, true);
    var tracks = new[] { document.Tracks[0], document.AddTrack(MediaKind.Video), document.AddTrack(MediaKind.Video) };
    for (var n = 0; n < count; n++) document.Insert(asset, tracks[n % 3].Id, n / 3 * 2000L);
    var watch = Stopwatch.StartNew();
    _ = document.DurationMs;
    var coldMs = watch.Elapsed.TotalMilliseconds;
    var iterations = 20000;
    long indexed = 0;
    watch.Restart();
    for (var n = 0; n < iterations; n++)
    {
        var time = n % (count / 3) * 2000L;
        indexed += document.TrackRange(tracks[n % 3].Id, time, time + 8000).Length;
        indexed += document.ClipBoundary(time, true) ?? 0;
    }
    var indexedMs = watch.Elapsed.TotalMilliseconds;
    long linear = 0;
    watch.Restart();
    for (var n = 0; n < iterations; n++)
    {
        var time = n % (count / 3) * 2000L;
        var track = tracks[n % 3].Id;
        long? boundary = null;
        foreach (var clip in document.Clips)
        {
            if (document.TrackFor(clip) == track && clip.StartMs < time + 8000 && clip.EndMs > time) linear++;
            if (clip.StartMs > time && (boundary is null || clip.StartMs < boundary)) boundary = clip.StartMs;
        }
        linear += boundary ?? 0;
    }
    if (linear != indexed) throw new InvalidOperationException("Indexed and linear results disagree.");
    Console.WriteLine($"{count} clips: cold index {coldMs:F2} ms, {iterations} indexed query pairs {indexedMs:F2} ms, linear {watch.Elapsed.TotalMilliseconds:F2} ms");
}
