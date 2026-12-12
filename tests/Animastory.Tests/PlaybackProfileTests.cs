using System.Text.Json;
using Animastory;

namespace Animastory.Tests;

public sealed class PlaybackProfileTests
{
    [Fact]
    public async Task RecordsRenderedFramesAndDistinguishesAudioAfterReopening()
    {
        var directory = Directory.CreateTempSubdirectory("animastory-profile-");
        var path = Path.Combine(directory.FullName, "profile.jsonl");
        try
        {
            using (var profile = new PlaybackProfile(path))
            {
                var audio = new Probe { IsPlaying = true, PositionMs = 100, Generation = 1 };
                profile.Start();
                profile.Frame();
                profile.ObserveAudio([(audio, false)]);
                profile.Sample(0, [(audio, false)], force: true);
                audio.PositionMs = 120;
                await Task.Delay(260);
                profile.ObserveAudio([(audio, false)]);
                profile.Sample(100, [(audio, false)], force: true);
                audio.Generation++;
                audio.PositionMs = 500;
                await Task.Delay(260);
                profile.ObserveAudio([(audio, false)]);
                profile.Sample(200, [(audio, false)], force: true);
                profile.Dispose();
                await profile.Completion.WaitAsync(TimeSpan.FromSeconds(5));
                var lines = File.ReadAllLines(path);
                Assert.Equal(3, lines.Length);
                using var first = JsonDocument.Parse(lines[0]);
                using var second = JsonDocument.Parse(lines[1]);
                using var third = JsonDocument.Parse(lines[2]);
                Assert.Equal(1, first.RootElement.GetProperty("topVideoRenderedFrames").GetInt32());
                Assert.Equal(0, first.RootElement.GetProperty("advancingAudioPlayers").GetInt32());
                Assert.Equal(1, second.RootElement.GetProperty("advancingAudioPlayers").GetInt32());
                Assert.Equal(0, third.RootElement.GetProperty("advancingAudioPlayers").GetInt32());
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class Probe : IPlaybackProbe
    {
        public bool IsPlaying { get; set; }
        public long? PositionMs { get; set; }
        public long Generation { get; set; }
    }
}
