using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;

namespace Animastory;

internal interface IPlaybackProbe
{
    bool IsPlaying { get; }
    long? PositionMs { get; }
    long Generation { get; }
}

internal sealed class PlaybackProfile : IDisposable
{
    private readonly Channel<string> output = Channel.CreateBounded<string>(new BoundedChannelOptions(32)
    {
        FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, SingleWriter = true
    });
    private readonly List<double> frames = [];
    private readonly List<double> ticks = [];
    private readonly List<double> opens = [];
    private readonly List<double> clears = [];
    private readonly Task writerTask;
    private long started = Stopwatch.GetTimestamp();
    private long lastFrame;
    private long lastTick;
    private long playbackStarted;
    private Guid runId;
    private double? firstFrameDelay;
    private int frameCount;
    private int errors;
    private readonly Dictionary<IPlaybackProbe, (long Generation, long Time)> audioPositions = [];
    private readonly HashSet<IPlaybackProbe> audioAdvanced = [];
    private long lastAudioPoll;

    internal PlaybackProfile(string path)
    {
        writerTask = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, true);
                await using var writer = new StreamWriter(file) { AutoFlush = true };
                await foreach (var line in output.Reader.ReadAllAsync()) await writer.WriteLineAsync(line);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        });
    }

    public static PlaybackProfile? Create() =>
        Environment.GetEnvironmentVariable("ANIMASTORY_PROFILE") == "1"
            ? new PlaybackProfile(Path.Combine(AppData.Root, "playback-profile.jsonl")) : null;

    public void Frame()
    {
        var now = Stopwatch.GetTimestamp();
        if (playbackStarted != 0 && firstFrameDelay is null)
            firstFrameDelay = Stopwatch.GetElapsedTime(playbackStarted, now).TotalMilliseconds;
        if (lastFrame != 0) frames.Add(Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds);
        lastFrame = now;
        frameCount++;
    }

    public void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        if (lastTick != 0) ticks.Add(Stopwatch.GetElapsedTime(lastTick, now).TotalMilliseconds);
        lastTick = now;
    }

    public void Error() => errors++;
    public void Start()
    {
        Pause();
        playbackStarted = Stopwatch.GetTimestamp();
        runId = Guid.NewGuid();
        started = playbackStarted;
    }
    public void Transition(bool open, long startedAt) =>
        (open ? opens : clears).Add(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

    public void ObserveAudio(IEnumerable<(IPlaybackProbe Probe, bool Video)> probes)
    {
        var now = Stopwatch.GetTimestamp();
        if (lastAudioPoll != 0 && Stopwatch.GetElapsedTime(lastAudioPoll, now).TotalMilliseconds < 250) return;
        lastAudioPoll = now;
        var active = new HashSet<IPlaybackProbe>();
        foreach (var (probe, video) in probes)
        {
            if (video || !probe.IsPlaying || probe.PositionMs is not long time) continue;
            active.Add(probe);
            if (audioPositions.TryGetValue(probe, out var previous) &&
                previous.Generation == probe.Generation && time > previous.Time) audioAdvanced.Add(probe);
            audioPositions[probe] = (probe.Generation, time);
        }
        foreach (var inactive in audioPositions.Keys.Except(active).ToArray()) audioPositions.Remove(inactive);
    }

    public void Sample(long position, IEnumerable<(IPlaybackProbe Probe, bool Video)> probes, bool force = false)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(started, now).TotalSeconds;
        if (elapsed < 1 && !force) return;
        if (elapsed <= 0) return;
        var items = probes.ToArray();
        long? workingSet = null;
        try { using var process = Process.GetCurrentProcess(); workingSet = process.WorkingSet64; }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { }
        var record = new
        {
            utc = DateTimeOffset.UtcNow, runId, positionMs = position, elapsedSeconds = elapsed,
            topVideoRenderedFrames = frameCount, topVideoRenderedFps = frameCount / elapsed,
            frameGapP95Ms = Percentile(frames), frameGapMaxMs = Max(frames),
            frameGapsOver250Ms = frames.Count(value => value > 250),
            firstFrameDelayMs = firstFrameDelay,
            trailingFrameGapMs = Stopwatch.GetElapsedTime(lastFrame != 0 ? lastFrame : playbackStarted, now).TotalMilliseconds,
            uiTickGapP95Ms = Percentile(ticks), uiTickGapMaxMs = Max(ticks),
            uiTickGapsOver250Ms = ticks.Count(value => value > 250),
            activeVideoPlayers = items.Count(item => item.Video && item.Probe.IsPlaying),
            activeAudioPlayers = items.Count(item => !item.Video && item.Probe.IsPlaying),
            advancingAudioPlayers = audioAdvanced.Count,
            openMaxMs = Max(opens), clearMaxMs = Max(clears), playbackErrors = errors,
            managedBytes = GC.GetTotalMemory(false), workingSetBytes = workingSet
        };
        output.Writer.TryWrite(JsonSerializer.Serialize(record));
        started = now;
        frames.Clear();
        ticks.Clear();
        opens.Clear();
        clears.Clear();
        frameCount = errors = 0;
        audioAdvanced.Clear();
    }

    public void Pause()
    {
        lastTick = lastFrame = 0;
        playbackStarted = 0;
        firstFrameDelay = null;
        audioPositions.Clear();
        audioAdvanced.Clear();
        lastAudioPoll = 0;
        started = Stopwatch.GetTimestamp();
        frames.Clear();
        ticks.Clear();
        opens.Clear();
        clears.Clear();
        frameCount = errors = 0;
    }

    private static double? Percentile(List<double> values) => values.Count == 0 ? null :
        values.Order().ElementAt((int)((values.Count - 1) * .95));
    private static double? Max(List<double> values) => values.Count == 0 ? null : values.Max();
    public void Dispose() => output.Writer.TryComplete();
    internal Task Completion => writerTask;
}
