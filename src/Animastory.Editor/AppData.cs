namespace Animastory;

internal static class AppData
{
    public static string Root { get; } = Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string Resolve(string localData)
    {
        var current = Path.Combine(localData, "Animastory");
        var previous = Path.Combine(localData, "AnimaStory");
        if (Directory.Exists(current) || !Directory.Exists(previous)) return current;

        try { Directory.Move(previous, current); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Directory.Exists(current) ? current : previous;
        }
        return current;
    }
}
