namespace Animastory;

public sealed record EditorCommand(string Action, string? Project = null, string? Value = null, string? Text = null,
    Guid? Track = null, long? TimeMs = null, Guid? Clip = null, bool? Playing = null);

public sealed record EditorReply(object? Data, string? Error = null)
{
    public const string PipeName = "animastory-editor-v1";
}
