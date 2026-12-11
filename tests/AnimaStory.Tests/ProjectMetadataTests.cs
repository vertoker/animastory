using AnimaStory;

namespace AnimaStory.Tests;

public sealed class ProjectMetadataTests
{
    [Fact]
    public void NamesStayFriendlyWhileIdsRemainPortable()
    {
        Assert.Equal("con-project", ProjectMetadataStore.NewId("CON", _ => false));
        Assert.Equal("project", ProjectMetadataStore.NewId("Привет", _ => false));
        Assert.Equal("my-movie-2", ProjectMetadataStore.NewId("My Movie!", id => id == "my-movie"));
    }

    [Fact]
    public void MetadataFallsBackForLegacyAndRejectsUnsafeLogoPaths()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Equal("legacy-id", ProjectMetadataStore.Read(directory.FullName, "legacy-id").Name);
            ProjectMetadataStore.Write(directory.FullName, new("My Film", "project-logo.png"));
            Assert.Equal(new ProjectMetadata("My Film", "project-logo.png"), ProjectMetadataStore.Read(directory.FullName, "legacy-id"));
            Assert.Throws<ArgumentException>(() => ProjectMetadataStore.Write(directory.FullName, new("Name", "../logo.png")));
            File.WriteAllText(Path.Combine(directory.FullName, ProjectMetadataStore.FileName), "{broken");
            Assert.Equal("legacy-id", ProjectMetadataStore.Read(directory.FullName, "legacy-id").Name);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void LogoMustHavePngOrJpegSignatureAndFitSizeLimit()
    {
        Assert.Equal("project-logo.png", ProjectMetadataStore.LogoName([137,80,78,71,13,10,26,10]));
        Assert.Equal("project-logo.jpg", ProjectMetadataStore.LogoName([255,216,255]));
        Assert.Throws<InvalidDataException>(() => ProjectMetadataStore.LogoName([1,2,3]));
        Assert.Throws<InvalidDataException>(() => ProjectMetadataStore.LogoName(new byte[ProjectMetadataStore.MaxLogoBytes + 1]));
    }
}
