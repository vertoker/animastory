namespace Animastory.Tests;

public sealed class NarrationTimingTests
{
    [Fact]
    public void ReadsAlignedSourceClockAndSkipsFormatting()
    {
        const string text = "🎙 **Квадра́т** … и корень";
        var timing = new NarrationTiming.Alignment(["Квадрат", "и", "корень"], [50, 1400, 1510]);
        var words = NarrationTiming.Map(text, 2200, timing, null);
        string Token(long ms) => NarrationTiming.At(words, ms) is { } word ? text.Substring(word.Offset, word.Length) : "";
        Assert.Equal("", Token(10));
        Assert.Equal("Квадра́т", Token(1399));
        Assert.Equal("и", Token(1400));
        Assert.Equal("корень", Token(2000));
        Assert.Equal("и", Token(1500));
    }

    [Fact]
    public void ChangedWordsAndInvalidTimesUseTheAudioEnvelope()
    {
        foreach (var bad in new NarrationTiming.Alignment?[] { null,
            new(["Old", "words"], [0, 100]), new(["One", "two"], [400, 200]),
            new(["One", "two"], [0, 5000]) })
        {
            var words = NarrationTiming.Map("One two", 4000, bad, [1, 1, 0, 0, 0, 0, 1, 1]);
            Assert.Equal(3000, words[1].StartMs);
        }
        Assert.Empty(NarrationTiming.Map("***", 2000, null, null));
    }
}
