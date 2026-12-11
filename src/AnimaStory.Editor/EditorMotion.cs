namespace AnimaStory;

internal static class EditorMotion
{
    public static bool Enabled { get; set; } = true;

    public static TimeSpan Duration(int milliseconds) =>
        Enabled ? TimeSpan.FromMilliseconds(milliseconds) : TimeSpan.Zero;
}
