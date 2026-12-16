namespace Animastory.Tests;

public sealed class ProjectBackupTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("animastory-backups-");
    private static readonly ProjectBackup Snapshot = new(1, "example", "AQID", [new string('a', 64)], "Example");

    [Fact]
    public void BackupsAreTextOnlySpacedAndBounded()
    {
        var start = DateTimeOffset.UtcNow;
        ProjectBackups.SavePrevious(root.FullName, Snapshot, 2, start);
        ProjectBackups.SavePrevious(root.FullName, Snapshot, 2, start.AddMinutes(1));
        Assert.Single(Directory.GetFiles(Path.Combine(root.FullName, "backups"), "*.json"));
        // Set the file timestamp because retention uses the filesystem clock across sessions.
        foreach (var file in Directory.GetFiles(Path.Combine(root.FullName, "backups"))) File.SetLastWriteTimeUtc(file, start.AddMinutes(-10).UtcDateTime);
        ProjectBackups.SavePrevious(root.FullName, Snapshot, 2, start.AddMinutes(10));
        ProjectBackups.SavePrevious(root.FullName, Snapshot, 2, start.AddMinutes(20));
        var files = Directory.GetFiles(Path.Combine(root.FullName, "backups"));
        Assert.Equal(2, files.Length);
        Assert.All(files, file => Assert.Contains("AQID", File.ReadAllText(file)));
    }

    [Fact]
    public void DefaultsAndSettingsRoundTrip()
    {
        var path = Path.Combine(root.FullName, "settings.json");
        var settings = AppSettings.Load(path);
        Assert.Equal("Timed", settings.AutosaveMode);
        Assert.Equal(1, settings.AutosaveMinutes);
        Assert.True(settings.BackupsEnabled);
        Assert.Equal(5, settings.BackupLimit);
        settings.AutosaveMode = "Manual"; settings.BackupLimit = 0;
        Assert.True(settings.Save());
        var loaded = AppSettings.Load(path);
        Assert.Equal("Manual", loaded.AutosaveMode);
        Assert.Equal(0, loaded.BackupLimit);
    }

    public void Dispose() => root.Delete(true);
}
