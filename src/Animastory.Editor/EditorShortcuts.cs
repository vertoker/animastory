using Avalonia.Input;

namespace Animastory;

internal enum AppCommand
{
    Undo, Redo, SelectAll, Cut, Copy, Paste,
    Bold, Italic, Highlight, Strikethrough, InlineCode, CodeBlock,
    Heading1, Heading2, Heading3, BulletList, NumberedList, TaskList, Quote,
    Table, Callout, LinkClip, ZoomIn, ZoomOut, ResetZoom, ToggleReading, LivePreview, Source,
    Play, PreviousClip, NextClip, ClipActions, Split, TrimStart, TrimEnd, MoveClip, MoveTrack, RemoveClip, DuplicateClip,
    StepLeft, StepRight, TrackUp, TrackDown,
    TimelineZoomIn, TimelineZoomOut, Import, InsertAsset, VideoTrack, AudioTrack,
    Projects, OpenProject, SaveProject, SaveToFolder, RefreshProjects, Settings, FullScreen,
    Media, Script, Video, Inspector, Session, Account
}

internal static class EditorShortcuts
{
    internal sealed record Definition(string Group, string Label, string Default = "", string? Alias = null);

    public static IReadOnlyDictionary<AppCommand, Definition> Definitions { get; } = new Dictionary<AppCommand, Definition>
    {
        [AppCommand.Undo] = new("Edit", "Undo", "Ctrl+Z"),
        [AppCommand.Redo] = new("Edit", "Redo", "Ctrl+Shift+Z", "Ctrl+Y"),
        [AppCommand.SelectAll] = new("Edit", "Select all", "Ctrl+A"),
        [AppCommand.Cut] = new("Edit", "Cut", "Ctrl+X", "Shift+Delete"),
        [AppCommand.Copy] = new("Edit", "Copy", "Ctrl+C", "Ctrl+Insert"),
        [AppCommand.Paste] = new("Edit", "Paste", "Ctrl+V", "Shift+Insert"),
        [AppCommand.Bold] = new("Script formatting", "Bold", "Ctrl+B"),
        [AppCommand.Italic] = new("Script formatting", "Italic", "Ctrl+I"),
        [AppCommand.Highlight] = new("Script formatting", "Highlight"),
        [AppCommand.Strikethrough] = new("Script formatting", "Strikethrough"),
        [AppCommand.InlineCode] = new("Script formatting", "Inline code"),
        [AppCommand.CodeBlock] = new("Script formatting", "Code block"),
        [AppCommand.Heading1] = new("Script formatting", "Heading 1"),
        [AppCommand.Heading2] = new("Script formatting", "Heading 2"),
        [AppCommand.Heading3] = new("Script formatting", "Heading 3"),
        [AppCommand.BulletList] = new("Script formatting", "Bulleted list"),
        [AppCommand.NumberedList] = new("Script formatting", "Numbered list"),
        [AppCommand.TaskList] = new("Script formatting", "Task list"),
        [AppCommand.Quote] = new("Script formatting", "Quote"),
        [AppCommand.Table] = new("Script formatting", "Insert table"),
        [AppCommand.Callout] = new("Script formatting", "Insert callout"),
        [AppCommand.LinkClip] = new("Script formatting", "Link clip to selected text"),
        [AppCommand.ZoomIn] = new("Script view", "Increase script size", "Ctrl+OemPlus", "Ctrl+Add"),
        [AppCommand.ZoomOut] = new("Script view", "Decrease script size", "Ctrl+OemMinus", "Ctrl+Subtract"),
        [AppCommand.ResetZoom] = new("Script view", "Reset script size", "Ctrl+D0"),
        [AppCommand.ToggleReading] = new("Script view", "Toggle reading view", "Ctrl+E"),
        [AppCommand.LivePreview] = new("Script view", "Live Preview"),
        [AppCommand.Source] = new("Script view", "Source"),
        [AppCommand.Play] = new("Timeline", "Play / Pause", "Space"),
        [AppCommand.PreviousClip] = new("Timeline", "Previous clip"),
        [AppCommand.NextClip] = new("Timeline", "Next clip"),
        [AppCommand.ClipActions] = new("Timeline", "Clip actions", "Apps", "Shift+F10"),
        [AppCommand.Split] = new("Timeline", "Split at playhead"),
        [AppCommand.TrimStart] = new("Timeline", "Trim start to playhead"),
        [AppCommand.TrimEnd] = new("Timeline", "Trim end to playhead"),
        [AppCommand.MoveClip] = new("Timeline", "Move start to playhead"),
        [AppCommand.MoveTrack] = new("Timeline", "Move to track"),
        [AppCommand.RemoveClip] = new("Timeline", "Remove clip", "Delete"),
        [AppCommand.DuplicateClip] = new("Timeline", "Duplicate clip", "Ctrl+D"),
        [AppCommand.StepLeft] = new("Timeline", "Step backward", "Left"),
        [AppCommand.StepRight] = new("Timeline", "Step forward", "Right"),
        [AppCommand.TrackUp] = new("Timeline", "Select track above", "Up"),
        [AppCommand.TrackDown] = new("Timeline", "Select track below", "Down"),
        [AppCommand.TimelineZoomIn] = new("Timeline", "Zoom in timeline"),
        [AppCommand.TimelineZoomOut] = new("Timeline", "Zoom out timeline"),
        [AppCommand.Import] = new("Timeline", "Import"),
        [AppCommand.InsertAsset] = new("Timeline", "Add to timeline"),
        [AppCommand.VideoTrack] = new("Timeline", "Video track"),
        [AppCommand.AudioTrack] = new("Timeline", "Audio track"),
        [AppCommand.Projects] = new("File", "Projects"),
        [AppCommand.OpenProject] = new("File", "Open Project…", "Ctrl+O"),
        [AppCommand.SaveProject] = new("File", "Save project", "Ctrl+S"),
        [AppCommand.SaveToFolder] = new("File", "Save to folder…"),
        [AppCommand.RefreshProjects] = new("File", "Refresh", "Ctrl+R"),
        [AppCommand.Settings] = new("View", "Settings"),
        [AppCommand.FullScreen] = new("View", "Toggle full screen", "F11"),
        [AppCommand.Media] = new("View", "Media"),
        [AppCommand.Script] = new("View", "Script"),
        [AppCommand.Video] = new("View", "Video"),
        [AppCommand.Inspector] = new("View", "Inspector"),
        [AppCommand.Session] = new("View", "Session"),
        [AppCommand.Account] = new("View", "Account")
    };

    public static string? MouseButton(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed => "MouseLeft",
        PointerUpdateKind.MiddleButtonPressed => "MouseMiddle",
        PointerUpdateKind.RightButtonPressed => "MouseRight",
        PointerUpdateKind.XButton1Pressed => "MouseBack",
        PointerUpdateKind.XButton2Pressed => "MouseForward",
        _ => null
    };

    public static string? MouseLabel(string position) => position switch
    {
        "MouseLeft" => "Left mouse button",
        "MouseMiddle" => "Middle mouse button",
        "MouseRight" => "Right mouse button",
        "MouseBack" => "Mouse back button",
        "MouseForward" => "Mouse forward button",
        "WheelUp" => "Mouse wheel up",
        "WheelDown" => "Mouse wheel down",
        "MouseWheel" => "Mouse wheel",
        _ => null
    };

    public static bool CanBindPointer(string position, KeyModifiers modifiers) =>
        position is not ("MouseLeft" or "MouseRight" or "WheelUp" or "WheelDown") || modifiers != KeyModifiers.None;

    public static bool CanBindKey(KeyEventArgs args)
    {
        var key = args.Key;
        if (key is Key.None or Key.Escape or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return false;
        return (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 ||
            key is >= Key.F1 and <= Key.F24 or Key.Delete or Key.Space or Key.Apps or Key.Left or Key.Right or Key.Up or Key.Down;
    }
}
