using Avalonia.Controls;
using Avalonia.Media;

namespace Animastory;

// A shared 24-unit optical grid keeps the editor's icons consistent across surfaces.
internal enum EditorIcon
{
    Import, AddTrack, Magnet, Split, TrimLeft, TrimRight, Delete, Undo, Redo, Expand, Restore, Move, Rotate, Scale,
    Media, Script, Video, Export, Inspector, Projects, Settings, Play, Pause, Previous, Next,
    Edit, Source, Reading, Bold, Italic, Blocks, Table, Link, Clip, More,
    Home, Add, Search, Close, Back, Folder, Minus, Highlight, Strikethrough, Code, CodeBlock, Callout, Narrate, Hidden, Muted, SpeechCursor,
    Filter, Sort, Refresh, Paste, FitTimeline, Outline, Up, Down
}

internal static class EditorIcons
{
    private static readonly IReadOnlyDictionary<EditorIcon, Geometry> Shapes = new Dictionary<EditorIcon, Geometry>
    {
        [EditorIcon.Up] = Shape("M12,4 L4,12 L5.5,13.5 L11,8 V20 H13 V8 L18.5,13.5 L20,12 Z"),
        [EditorIcon.Down] = Shape("M12,20 L4,12 L5.5,10.5 L11,16 V4 H13 V16 L18.5,10.5 L20,12 Z"),
        [EditorIcon.Outline] = Shape("M3,4 H7 V8 H3 Z M9,5 H21 V7 H9 Z M6,10 H9 V13 H6 Z M11,10.5 H21 V12.5 H11 Z M6,16 H9 V19 H6 Z M11,16.5 H21 V18.5 H11 Z"),
        [EditorIcon.Filter] = Shape("M2,4 H22 V6 L15,13 V19 L9,22 V13 L2,6 Z M5,6 L11,12 V18.8 L13,17.8 V12 L19,6 Z"),
        [EditorIcon.FitTimeline] = Shape("M2,4 H4 V20 H2 Z M20,4 H22 V20 H20 Z M6,12 L10,8 V11 H14 V8 L18,12 L14,16 V13 H10 V16 Z"),
        [EditorIcon.Sort] = Shape("M3,5 H15 V7 H3 Z M3,11 H12 V13 H3 Z M3,17 H9 V19 H3 Z M17,5 H19 V16 L22,13 L23.4,14.4 L18,20 L12.6,14.4 L14,13 L17,16 Z"),
        [EditorIcon.Refresh] = Shape("M20,3 V10 H13 L16.4,6.6 A6.5,6.5 0 1 0 18.3,14 H20.4 A8.5,8.5 0 1 1 17.8,5.2 Z"),
        [EditorIcon.Paste] = Shape("M8,3 H10 V1 H14 V3 H16 V5 H20 V22 H4 V5 H8 Z M8,7 H6 V20 H18 V7 H16 V9 H8 Z M10,5 V7 H14 V5 Z M8,12 H16 V14 H8 Z M8,16 H14 V18 H8 Z"),
        [EditorIcon.Import] = Shape("M11,2 H13 V12 L17,8 L18.5,9.5 L12,16 L5.5,9.5 L7,8 L11,12 Z M3,14 H5 V19 H19 V14 H21 V21 H3 Z"),
        [EditorIcon.AddTrack] = Shape("M2,4 H22 V10 H2 Z M4,6 V8 H20 V6 Z M2,13 H11 V15 H4 V18 H11 V20 H2 Z M16,12 H18 V15 H22 V17 H18 V21 H16 V17 H12 V15 H16 Z"),
        [EditorIcon.Magnet] = Shape("M3,10 H9 V14 A3,3 0 0 0 15,14 V10 H21 V14 A9,9 0 0 1 3,14 Z M5,12 V14 A7,7 0 0 0 19,14 V12 H17 V14 A5,5 0 0 1 7,14 V12 Z M3,3 H9 V8 H3 Z M15,3 H21 V8 H15 Z"),
        [EditorIcon.Split] = Shape("M6,2 A4,4 0 1 0 6,10 A4,4 0 1 0 6,2 Z M6,4 A2,2 0 1 0 6,8 A2,2 0 1 0 6,4 Z M6,14 A4,4 0 1 0 6,22 A4,4 0 1 0 6,14 Z M6,16 A2,2 0 1 0 6,20 A2,2 0 1 0 6,16 Z M8,8 L10,7 L22,19 H19 Z M8,16 L19,5 H22 L10,17 Z"),
        [EditorIcon.TrimLeft] = Shape("M9,3 H11 V21 H9 Z M13,6 H22 V18 H13 V16 H20 V8 H13 Z M2,6 H7 V8 H2 Z M2,16 H7 V18 H2 Z"),
        [EditorIcon.TrimRight] = Shape("M13,3 H15 V21 H13 Z M11,6 H2 V18 H11 V16 H4 V8 H11 Z M17,6 H22 V8 H17 Z M17,16 H22 V18 H17 Z"),
        [EditorIcon.Delete] = Shape("M3,5 H9 V3 H15 V5 H21 V7 H3 Z M5,9 H7 V19 H17 V9 H19 V21 H5 Z M9,9 H11 V17 H9 Z M13,9 H15 V17 H13 Z"),
        [EditorIcon.Undo] = Shape("M2,9 L9,2 V8 H15 A7,7 0 0 1 15,22 H7 V20 H15 A5,5 0 0 0 15,10 H9 V16 Z"),
        [EditorIcon.Redo] = Shape("M22,9 L15,2 V8 H9 A7,7 0 0 0 9,22 H17 V20 H9 A5,5 0 0 1 9,10 H15 V16 Z"),
        [EditorIcon.Expand] = Shape("M3,3 H10 V5 H5 V10 H3 Z M14,3 H21 V10 H19 V5 H14 Z M3,14 H5 V19 H10 V21 H3 Z M14,19 H19 V14 H21 V21 H14 Z"),
        [EditorIcon.Restore] = Shape("M3,8 H8 V3 H10 V10 H3 Z M14,3 H16 V8 H21 V10 H14 Z M3,14 H10 V21 H8 V16 H3 Z M14,14 H21 V16 H16 V21 H14 Z"),
        [EditorIcon.Move] = Shape("M12,1 L17,6 H13 V11 H18 V7 L23,12 L18,17 V13 H13 V18 H17 L12,23 L7,18 H11 V13 H6 V17 L1,12 L6,7 V11 H11 V6 H7 Z"),
        [EditorIcon.Rotate] = Shape("M3,3 V11 H11 L8,8 A6,6 0 1 1 6,14 H3 A9,9 0 1 0 6,6 Z"),
        [EditorIcon.Scale] = Shape("M3,12 H12 V21 H3 Z M5,14 V19 H10 V14 Z M13,3 H21 V11 L18,8 L14,12 L12,10 L16,6 Z"),
        [EditorIcon.Media] = Shape("M3,5 H21 V19 H3 Z M5,7 V17 H19 V7 Z M6,15 L10,11 L13,14 L15,12 L18,15 V16 H6 Z M15,8 A1.5,1.5 0 1 0 15,11 A1.5,1.5 0 1 0 15,8 Z"),
        [EditorIcon.Script] = Shape("M5,3 H19 V21 H5 Z M7,5 V19 H17 V5 Z M9,8 H15 V9.5 H9 Z M9,11.5 H15 V13 H9 Z M9,15 H13 V16.5 H9 Z"),
        [EditorIcon.Export] = Shape("M11,15 V5.8 L7.4,9.4 L6,8 L12,2 L18,8 L16.6,9.4 L13,5.8 V15 Z M3,13 H5 V19 H19 V13 H21 V21 H3 Z"),
        [EditorIcon.Video] = Shape("M3,4 H21 V17 H3 Z M5,6 V15 H19 V6 Z M10,8 L15,10.5 L10,13 Z M5,19 H13 V21 H5 Z M15,19 H19 V21 H15 Z"),
        [EditorIcon.Inspector] = Shape("M3,4 H21 V20 H3 Z M5,6 V18 H12 V6 Z M14,6 V18 H19 V6 Z M15,8 H18 V9.5 H15 Z M15,11 H18 V12.5 H15 Z"),
        [EditorIcon.Projects] = Shape("M3,5 H10 L12,7 H21 V19 H3 Z M5,9 V17 H19 V9 Z"),
        [EditorIcon.Folder] = Shape("M3,5 H10 L12,7 H21 V19 H3 Z M5,9 V17 H19 V9 Z"),
        [EditorIcon.Settings] = Shape("M10,2 H14 L14.5,4.2 L16,4.9 L18,3.8 L20.2,6 L19.1,8 L19.8,9.5 L22,10 V14 L19.8,14.5 L19.1,16 L20.2,18 L18,20.2 L16,19.1 L14.5,19.8 L14,22 H10 L9.5,19.8 L8,19.1 L6,20.2 L3.8,18 L4.9,16 L4.2,14.5 L2,14 V10 L4.2,9.5 L4.9,8 L3.8,6 L6,3.8 L8,4.9 L9.5,4.2 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 Z"),
        [EditorIcon.Play] = Shape("M6,3 L20,12 L6,21 Z"),
        [EditorIcon.Pause] = Shape("M6,4 H10 V20 H6 Z M14,4 H18 V20 H14 Z"),
        [EditorIcon.Previous] = Shape("M4,4 H6 V20 H4 Z M19,4 L8,12 L19,20 Z"),
        [EditorIcon.Next] = Shape("M18,4 H20 V20 H18 Z M5,4 L16,12 L5,20 Z"),
        [EditorIcon.Edit] = Shape("M4,16 L15,5 L19,9 L8,20 H4 Z M16.5,3.5 L18,2 L22,6 L20.5,7.5 Z M6,17 V18 H7 L16.5,8.5 L15.5,7.5 Z"),
        [EditorIcon.Source] = Shape("M8,5 L1,12 L8,19 L9.5,17.5 L4,12 L9.5,6.5 Z M16,5 L14.5,6.5 L20,12 L14.5,17.5 L16,19 L23,12 Z M13,3 L9,21 H11 L15,3 Z"),
        [EditorIcon.Reading] = Shape("M12,4 C6.5,4 3,7 1,12 C3,17 6.5,20 12,20 C17.5,20 21,17 23,12 C21,7 17.5,4 12,4 Z M12,6 C16,6 19,8 20.8,12 C19,16 16,18 12,18 C8,18 5,16 3.2,12 C5,8 8,6 12,6 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 Z"),
        [EditorIcon.Bold] = Shape("M6,3 H13 C17,3 19,5 19,8 C19,10 18,11 16.5,11.8 C18.5,12.4 20,14 20,16 C20,19 17.5,21 13,21 H6 Z M9,6 V10.5 H13 C15,10.5 16,9.6 16,8.2 C16,6.8 15,6 13,6 Z M9,13.3 V18 H13 C15.5,18 17,17.3 17,15.7 C17,14.1 15.5,13.3 13,13.3 Z"),
        [EditorIcon.Italic] = Shape("M10,3 H20 V5 H16.5 L10,19 H14 V21 H4 V19 H7.5 L14,5 H10 Z"),
        [EditorIcon.Blocks] = Shape("M3,4 H5 V10 H12 V4 H14 V20 H12 V12 H5 V20 H3 Z M17,7 H22 V9 H17 Z M17,12 H22 V14 H17 Z M17,17 H22 V19 H17 Z"),
        [EditorIcon.Table] = Shape("M3,4 H21 V20 H3 Z M5,6 V10 H11 V6 Z M13,6 V10 H19 V6 Z M5,12 V18 H11 V12 Z M13,12 V18 H19 V12 Z"),
        [EditorIcon.Link] = Shape("M9.3,14.7 L14.7,9.3 L16.1,10.7 L10.7,16.1 Z M14,4 L16,2 C18,0 21,1 22,3 C23,5 23,7 21,9 L18,12 L16.6,10.6 L19.6,7.6 C20.8,6.4 20.8,4.8 19.6,3.9 C18.7,3 17.4,3.4 16.8,4 L15.4,5.4 Z M8,12 L6.6,13.4 L4.4,15.6 C3.2,16.8 3.2,18.3 4.4,19.5 C5.5,20.5 7,20.5 8.2,19.3 L10.6,16.9 L12,18.3 L9.6,20.7 C7.6,22.7 4.8,22.7 3,20.9 C1,19 1,16.2 3,14.2 L6.6,10.6 Z"),
        [EditorIcon.Clip] = Shape("M3,5 H21 V19 H3 Z M5,7 V17 H19 V7 Z M10,8 L16,12 L10,16 Z"),
        [EditorIcon.More] = Shape("M5,10 A2,2 0 1 0 5,14 A2,2 0 1 0 5,10 Z M12,10 A2,2 0 1 0 12,14 A2,2 0 1 0 12,10 Z M19,10 A2,2 0 1 0 19,14 A2,2 0 1 0 19,10 Z"),
        [EditorIcon.Home] = Shape("M2,11 L12,3 L22,11 L20.7,12.6 L19,11.2 V21 H14 V15 H10 V21 H5 V11.2 L3.3,12.6 Z"),
        [EditorIcon.Add] = Shape("M11,4 H13 V11 H20 V13 H13 V20 H11 V13 H4 V11 H11 Z"),
        [EditorIcon.Minus] = Shape("M4,11 H20 V13 H4 Z"),
        [EditorIcon.SpeechCursor] = Shape("M2,4 H22 V6 H2 Z M2,11 H6 V13 H2 Z M8,8 H19 V16 H8 Z M10,10 V14 H17 V10 Z M21,11 H23 V13 H21 Z M2,18 H16 V20 H2 Z"),
        [EditorIcon.Search] = Shape("M10,3 A7,7 0 1 0 14.5,15.4 L20,21 L21.5,19.5 L16,14 A7,7 0 0 0 10,3 Z M10,5 A5,5 0 1 1 10,15 A5,5 0 1 1 10,5 Z"),
        [EditorIcon.Close] = Shape("M5,3.6 L12,10.6 L19,3.6 L20.4,5 L13.4,12 L20.4,19 L19,20.4 L12,13.4 L5,20.4 L3.6,19 L10.6,12 L3.6,5 Z"),
        [EditorIcon.Back] = Shape("M12,3 L3,12 L12,21 L13.5,19.5 L7,13 H21 V11 H7 L13.5,4.5 Z"),
        [EditorIcon.Highlight] = Shape("M14,2 L22,10 L12,20 L7,20 L4,17 L4,12 Z M14,5 L7,12 V15 L9,17 H11 L19,10 Z M2,21 H15 V23 H2 Z"),
        [EditorIcon.Strikethrough] = Shape("M6,8 C6,5 8,3 12,3 C15,3 17,4 18,6 L16,8 C15,6 14,6 12,6 C10,6 9,7 9,8 Z M3,10 H21 V12 H3 Z M15,14 H18 C19,18 16,21 12,21 C9,21 6,20 5,18 L7,16 C8,18 10,18 12,18 C14,18 16,17 15,14 Z"),
        [EditorIcon.Code] = Shape("M8,5 L1,12 L8,19 L10,17 L5,12 L10,7 Z M16,5 L14,7 L19,12 L14,17 L16,19 L23,12 Z"),
        [EditorIcon.CodeBlock] = Shape("M2,3 H22 V21 H2 Z M4,5 V19 H20 V5 Z M9,8 L5,12 L9,16 L10.5,14.5 L8,12 L10.5,9.5 Z M15,8 L13.5,9.5 L16,12 L13.5,14.5 L15,16 L19,12 Z"),
        [EditorIcon.Callout] = Shape("M3,3 H21 V17 H11 L5,22 V17 H3 Z M5,5 V15 H7 V18 L10,15 H19 V5 Z M11,7 H13 V11 H11 Z M11,12 H13 V14 H11 Z"),
        [EditorIcon.Hidden] = Shape("M2,3 L3.5,1.5 L22,20 L20.5,21.5 Z M8,5 Q17,1 23,12 Q22,15 19,17 L17.5,15.5 Q20,13.5 20.7,12 Q16,4 9.5,6.6 Z M5,7 L6.5,8.5 Q4,10 3.3,12 Q8,20 14.5,17.4 L16,19 Q7,23 1,12 Q2,9 5,7 Z"),
        [EditorIcon.Muted] = Shape("M3,9 H7 L12,5 V19 L7,15 H3 Z M14,9 L15.5,7.5 L18,10 L20.5,7.5 L22,9 L19.5,11.5 L22,14 L20.5,15.5 L18,13 L15.5,15.5 L14,14 L16.5,11.5 Z"),
        [EditorIcon.Narrate] = Shape("M3,9 H7 L12,5 V19 L7,15 H3 Z M14,9 C16,10 16,14 14,15 L15,17 C19,15 19,9 15,7 Z M17,5 C22,8 22,16 17,19 L18,21 C25,17 25,7 18,3 Z")
    };

    private static Geometry Shape(string path) => Geometry.Parse(path);

    public static Geometry Data(EditorIcon icon) => Shapes[icon];
    public static PathIcon Create(EditorIcon icon) => new() { Data = Data(icon), Width = 18, Height = 18 };
}
