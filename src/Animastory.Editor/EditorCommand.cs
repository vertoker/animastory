namespace Animastory;

public sealed record EditorCommand(string Action, string? Project = null, string? Value = null, string? Text = null,
    Guid? Track = null, long? TimeMs = null, Guid? Clip = null, bool? Playing = null);

public sealed record EditorReply(object? Data, string? Error = null)
{
    public static string PipeName
    {
        get
        {
            var suffix = Environment.GetEnvironmentVariable("ANIMASTORY_PIPE_SUFFIX");
            return suffix is { Length: > 0 and <= 32 } && suffix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
                ? "animastory-editor-v1-" + suffix : "animastory-editor-v1";
        }
    }
}
