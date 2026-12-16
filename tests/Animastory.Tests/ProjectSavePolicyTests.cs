namespace Animastory.Tests;

public sealed class ProjectSavePolicyTests
{
    [Theory]
    [InlineData("Manual", 120, false)]
    [InlineData("Timed", 59, false)]
    [InlineData("Timed", 60, true)]
    [InlineData("After each action", 0, true)]
    public void AutosaveModesDecideWhenPendingChangesAreSaved(string mode, int seconds, bool expected)
    {
        var start = DateTimeOffset.UtcNow;
        Assert.Equal(expected, ProjectSavePolicy.IsDue(mode, 1, start, start.AddSeconds(seconds)));
    }

    [Fact]
    public void MetadataOnlyChangeIsPendingEvenWithoutDocumentChanges()
    {
        Assert.True(ProjectSavePolicy.NeedsCheckpoint(1, 1, 0, 1, true, 1, 0));
        Assert.True(ProjectSavePolicy.NeedsCheckpoint(1, 1, 0, 1, false, 0, 0));
        Assert.False(ProjectSavePolicy.NeedsCheckpoint(1, 1, 1, 1, true, 1, 1));
    }

    [Fact]
    public async Task FailedFolderExportLeavesCheckpointPendingAndRetryCommits()
    {
        var folder = Directory.CreateTempSubdirectory("animastory-checkpoint-");
        try
        {
            var saved = 0;
            var flushes = 0;
            var writes = 0;
            Task Flush() { flushes++; return Task.CompletedTask; }
            Task FailExport() { writes++; throw new IOException("folder unavailable"); }
            await Assert.ThrowsAsync<IOException>(() => ProjectSavePolicy.CheckpointAsync(Flush, FailExport, () => saved = 1));
            Assert.Equal(0, saved);
            Assert.True(ProjectSavePolicy.NeedsCheckpoint(saved, 1, 0, 0, true, 0, 0));
            async Task Export() { writes++; await File.WriteAllTextAsync(Path.Combine(folder.FullName, "project.json"), "saved"); }
            await ProjectSavePolicy.CheckpointAsync(Flush, Export, () => saved = 1);
            Assert.Equal("saved", await File.ReadAllTextAsync(Path.Combine(folder.FullName, "project.json")));
            Assert.Equal(1, saved);
            Assert.Equal(2, flushes);
            Assert.Equal(2, writes);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task ShutdownCanSaveManualPendingChangesOnceAndSkipCleanState()
    {
        var last = DateTimeOffset.UtcNow;
        Assert.False(ProjectSavePolicy.IsDue("Manual", 1, last, last.AddHours(1)));
        long saved = 0;
        var writes = 0;
        async Task CloseCheckpoint()
        {
            if (ProjectSavePolicy.NeedsCheckpoint(saved, 1, 0, 0, true, saved, 0))
                await ProjectSavePolicy.CheckpointAsync(() => Task.CompletedTask, () => { writes++; return Task.CompletedTask; }, () => saved = 1);
        }
        await CloseCheckpoint();
        await CloseCheckpoint();
        Assert.Equal(1, writes);
    }
}
