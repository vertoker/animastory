using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Animastory;

public sealed record ProjectMetadata(string Name, string? Logo = null);

public static class ProjectMetadataStore
{
    public const string FileName = "metadata.json";
    private const string LastOpenedFile = ".last-opened";
    public const int MaxLogoBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9" };

    internal static DateTimeOffset? ReadLastOpened(string directory)
    {
        try
        {
            var value = File.ReadAllText(Path.Combine(directory, LastOpenedFile));
            return DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static void RecordOpen(string directory)
    {
        var path = Path.Combine(directory, LastOpenedFile);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static DateTimeOffset? ReadLastUpdated(string directory)
    {
        DateTimeOffset? latest = null;
        foreach (var path in new[] { Path.Combine(directory, FileName), Path.Combine(directory, "editing", "timeline.json") })
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                var time = new DateTimeOffset(info.LastWriteTimeUtc);
                if (latest is null || time > latest) latest = time;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return latest;
    }
    public static ProjectMetadata Read(string directory, string fallback)
    {
        try
        {
            var value = JsonSerializer.Deserialize<ProjectMetadata>(File.ReadAllText(Path.Combine(directory, FileName)), Json);
            if (value is not null && !string.IsNullOrWhiteSpace(value.Name) && value.Name.Length <= 120)
                return value with { Logo = value.Logo is "project-logo.png" or "project-logo.jpg" ? value.Logo : null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new(fallback);
    }
    public static void Write(string directory, ProjectMetadata value)
    {
        var name = value.Name.Trim();
        if (name.Length is < 1 or > 120) throw new ArgumentException("Enter a project name of up to 120 characters.");
        if (value.Logo is not (null or "project-logo.png" or "project-logo.jpg")) throw new ArgumentException("Invalid project logo.");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value with { Name = name }, Json));
        File.Move(path + ".tmp", path, true);
    }
    public static string NewId(string name, Func<string, bool> exists)
    {
        var text = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (text.Length > 50) text = text[..50].TrimEnd('-');
        if (text.Length == 0) text = "project";
        if (IsReservedFileStem(text)) text += "-project";
        var candidate = text;
        for (var n = 2; exists(candidate); n++) candidate = $"{text}-{n}";
        return candidate;
    }

    internal static bool IsReservedFileStem(string name) => Reserved.Contains(name.Split('.', 2)[0]);

    public static string LogoName(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxLogoBytes) throw new InvalidDataException("Choose a PNG or JPEG under 2 MB.");
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "project-logo.png";
        if (bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255) return "project-logo.jpg";
        throw new InvalidDataException("Choose a PNG or JPEG image.");
    }
}
