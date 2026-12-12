using Bit.Bcrdt;
using System.Text;

namespace Animastory.Tests;

public sealed class UnicodeTests
{
    [Fact]
    public void Utf8RoundTripPreservesAllScriptsAndCombiningStressInAClip()
    {
        const string phrase = "العربية हिन्दी 日本語 👩🏽‍💻 за́мок";
        const string prefix = "# Français\n";
        using var source = new BcrdtDocument();
        using var target = new BcrdtDocument();
        var writer = new StoryboardDocument(source);
        var reader = new StoryboardDocument(target);

        var text = prefix + phrase;
        writer.Edit(0, 0, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)));
        writer.Attach(prefix.Length, phrase.Length, "絵.png");
        target.ApplyUpdate(source.EncodeStateAsUpdate());

        Assert.Equal(text, reader.Script);
        Assert.Equal(phrase, Assert.Single(reader.Clips()).Quote);
        Assert.Equal("絵.png", Assert.Single(reader.Clips()).Name);
    }
}
