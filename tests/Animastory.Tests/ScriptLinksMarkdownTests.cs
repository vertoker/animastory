using Animastory;

namespace Animastory.Tests;

public class ScriptLinksMarkdownTests
{
    [Fact]
    public void OverlappingAndLegacyLinksRoundTripWithFormattingAndUnicode()
    {
        const string text = "# **Hello** 🎬 world";
        var clip = Guid.NewGuid();
        ClipLink[] links = [new(Guid.NewGuid().ToString("N"), "映像.mp4", 2, 9, text.Substring(2, 9), clip),
            new(Guid.NewGuid().ToString("N"), "legacy", 5, 10, text.Substring(5, 10))];
        var source = ScriptLinksMarkdown.Write(text, links);
        var parsed = ScriptLinksMarkdown.Read(source);
        Assert.True(parsed.Valid);
        Assert.Equal(text, parsed.Text);
        Assert.Equal(2, parsed.Ranges.Count);
        foreach (var link in links)
        {
            var range = Assert.Single(parsed.Ranges, range => range.Id == link.Id);
            Assert.Equal((link.Name, link.TimelineClipId, link.Start, link.Length), (range.Name, range.ClipId, range.Start, range.Length));
        }
        for (var i = 0; i <= text.Length; i++)
            Assert.Equal(i, parsed.Offsets[ScriptLinksMarkdown.SourceOffset(parsed, i)]);
    }

    [Fact]
    public void IncompleteMarkersAreNotAcceptedAsLinkChanges()
    {
        var link = new ClipLink(Guid.NewGuid().ToString("N"), "clip.mp4", 0, 3, "one", Guid.NewGuid());
        var source = ScriptLinksMarkdown.Write("one", [link]);
        var close = source.IndexOf("<!--/a:", StringComparison.Ordinal);
        var end = source.IndexOf("-->", close, StringComparison.Ordinal) + 3;
        Assert.False(ScriptLinksMarkdown.Read(source.Remove(close, end - close)).Valid);
    }

    [Fact]
    public void InvalidClipIdMakesProjectionInvalid()
    {
        var link = new ClipLink(Guid.NewGuid().ToString("N"), "clip", 0, 3, "one", Guid.NewGuid());
        var source = ScriptLinksMarkdown.Write("one", [link]);
        var malformed = source.Replace(link.TimelineClipId!.Value.ToString("D"), new string('-', 36));
        Assert.False(ScriptLinksMarkdown.Read(malformed).Valid);
    }

    [Fact]
    public void SelectionInsideMarkersUsesOnlyPlainText()
    {
        var link = new ClipLink(Guid.NewGuid().ToString("N"), "clip", 0, 3, "one", Guid.NewGuid());
        var source = ScriptLinksMarkdown.Write("one two", [link]);
        var start = source.IndexOf("<!--a:", StringComparison.Ordinal) + 4;
        var end = source.IndexOf("<!--/a:", StringComparison.Ordinal) + 5;
        Assert.Equal("one", ScriptLinksMarkdown.SelectedText(source, start, end - start));
        Assert.Equal("", ScriptLinksMarkdown.SelectedText(source, start, 3));
    }

    [Fact]
    public void SourceEditsPreserveLegacyOrphanLinks()
    {
        using var state = new Bit.Bcrdt.BcrdtDocument();
        var project = new StoryboardDocument(state);
        project.Append("first second");
        var orphan = project.Attach(0, 5, "old.mp4");
        project.Edit(0, 5, "");
        var visible = project.Attach(1, 6, "new.mp4");
        var parsed = ScriptLinksMarkdown.Read(ScriptLinksMarkdown.Write(project.Script, project.Clips()));
        project.UpdateMarkdownLinks(parsed.Ranges, parsed.Ranges.Select(range => range.Id).ToHashSet());
        Assert.Contains(project.Clips(), link => link.Id == orphan && link.Start is null);
        Assert.Contains(project.Clips(), link => link.Id == visible);
    }

    [Fact]
    public async Task SourceRangeChangesUpdateAnchorsAndKeepPlainScript()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await using var project = await ProjectConnection.OpenLocalAsync("markdown-links", directory.FullName);
            project.Project.Append("one two three");
            var id = project.Project.AttachClip(0, 7, Guid.NewGuid(), "voice.wav");
            var source = ScriptLinksMarkdown.Write(project.Project.Script, project.Project.Clips());
            var parsed = ScriptLinksMarkdown.Read(source.Replace("one two", "one bright two"));
            project.Project.Edit(4, 0, "bright ");
            project.Project.UpdateMarkdownLinks(parsed.Ranges);
            Assert.Equal("one bright two three", project.Project.Script);
            Assert.Equal("one bright two", Assert.Single(project.Project.Clips()).Quote);
            Assert.Equal(id, Assert.Single(project.Project.Clips()).Id);
            project.Project.UpdateMarkdownLinks([]);
            Assert.Empty(project.Project.Clips());
        }
        finally { directory.Delete(recursive: true); }
    }
}
