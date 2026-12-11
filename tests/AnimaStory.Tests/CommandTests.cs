using Bit.Bcrdt;

namespace AnimaStory.Tests;

public sealed class CommandTests
{
    [Fact]
    public void AmbiguousTargetsLeaveTheScriptAndLinksIntact()
    {
        using var state = new BcrdtDocument();
        var project = new StoryboardDocument(state);
        project.Edit(0, 0, "One lighthouse, another lighthouse.");

        Assert.Throws<InvalidOperationException>(() => project.ReplaceUnique("lighthouse", "tower"));
        Assert.Throws<InvalidOperationException>(() => project.AttachUnique("lighthouse", "sketch.png"));
        Assert.Equal("One lighthouse, another lighthouse.", project.Script);
        Assert.Empty(project.Clips());
    }

    [Fact]
    public void UniqueTargetsCanBeEditedAndLinkedWithoutReplacingTheDocument()
    {
        using var state = new BcrdtDocument();
        var project = new StoryboardDocument(state);
        project.Edit(0, 0, "# Scene\nза́мок and the shore");
        project.AttachUnique("shore", "岸.png");
        project.ReplaceUnique("за́мок", "замо́к");

        Assert.Equal("# Scene\nзамо́к and the shore", project.Script);
        Assert.Equal("shore", Assert.Single(project.Clips()).Quote);
    }
}
