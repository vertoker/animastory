using Bit.Bcrdt;

namespace Animastory.Tests;

public sealed class StoryboardTests
{
    [Fact]
    public void AnchorSurvivesTypingBeforeTheWordAndKeepsMetadataWhenDeleted()
    {
        using var state = new BcrdtDocument();
        var project = new StoryboardDocument(state);
        project.Edit(0, 0, "Наш за́мок");
        project.Attach(4, 6, "Рисунок.png");
        project.Edit(0, 0, "Вот ");

        var linked = Assert.Single(project.Clips());
        Assert.Equal(8, linked.Start);
        Assert.Equal("за́мок", linked.Quote);

        project.Edit(8, 6, "");
        var orphan = Assert.Single(project.Clips());
        Assert.Null(orphan.Start);
        Assert.Equal("Рисунок.png", orphan.Name);
    }

    [Theory]
    [InlineData(11, 22)]
    [InlineData(22, 11)]
    public void ConcurrentTextAndClipEditsConvergeWithoutOverwritingEitherReplica(int firstId, int secondId)
    {
        using var first = new BcrdtDocument(new BcrdtDocumentOptions { ClientId = (ulong)firstId });
        using var second = new BcrdtDocument(new BcrdtDocumentOptions { ClientId = (ulong)secondId });
        var desktop = new StoryboardDocument(first);
        var phone = new StoryboardDocument(second);
        desktop.Edit(0, 0, "Маяк");
        second.ApplyUpdate(first.EncodeStateAsUpdate());
        desktop.Edit(0, 0, "Наш ");
        phone.Edit(4, 0, " у моря");
        phone.Attach(0, 4, "Маяк.mp4");

        var deltaOne = first.EncodeStateAsUpdate(second.GetStateVector());
        var deltaTwo = second.EncodeStateAsUpdate(first.GetStateVector());
        first.ApplyUpdate(deltaTwo);
        second.ApplyUpdate(deltaOne);
        second.ApplyUpdate(deltaOne);

        Assert.Equal("Наш Маяк у моря", desktop.Script);
        Assert.Equal(desktop.Script, phone.Script);
        Assert.Equal(desktop.Clips(), phone.Clips());
        Assert.Equal("Маяк", Assert.Single(desktop.Clips()).Quote);
    }

    [Fact]
    public void SeveralClipsCanShareAWord()
    {
        using var state = new BcrdtDocument();
        var project = new StoryboardDocument(state);
        project.Edit(0, 0, "кадр");
        project.Attach(0, 4, "Кадр.png");
        project.Attach(0, 4, "Вставка.mp4");

        Assert.Equal(new[] { "Вставка.mp4", "Кадр.png" }, project.Clips().Select(c => c.Name).Order());
        Assert.All(project.Clips(), c => Assert.Equal("кадр", c.Quote));
    }
}
