# Editing workflow and delivery

## Global constraints

Use the existing master checkout. Keep source and documentation in English, localize the interface and preserve existing projects and clip references. Test in disposable workspaces and use the mathematics lesson for read-only real media checks. Project output defaults to 1280 × 720, 30 fps, 16:9. Timeline times are stored in milliseconds, displayed as zero-based frames. Keep the compact editor usable without a mouse. Never overwrite source media.

## Iteration 1 — Workspace, script and transport

- Use continuous surfaces for the script, media, viewer and timeline. Remove outer gutters, redundant outlines and rounded masks on video. Retain the resize handle and internal space around controls.
- Show project resolution, frame rate and aspect ratio by the transport. Display current time, duration and ruler labels as mm:ss.ff, adding hours if needed. Frame 00 is the first frame of a second.
- Toggle the desktop Media, Script and Export panels independently with at most one open. A second press leaves the large viewer. Keep programmatic Video navigation and the mobile editing workspace.
- Separate view, narration and follow tools from Markdown tools. Cycle view mode on click. Hold or double-click opens direct selection. Visibly dim unavailable controls and expose their tooltips.
- Derive the link strip from the caret. Collapse unused height, retain each jump and unlink action, and allow creating links with an explicit range. Express clip boundaries and IDs in editable Markdown. Preserve CRDT anchors, legacy projects, overlapping ranges and text for narration.

## Iteration 2 — Timeline and media

- Use a compact media browser with one-line entries, thumbnails and metadata. Replace the Add button with a context action. Support Ctrl, Shift and rectangle selection, multi-drop previews, compatible target rows and cancellation.
- Use overwrite editing on drop. Preserve both surviving portions of a covered clip with correct source offsets. Preview the actual occupied span. Trim from either edge and recover available source without crossing adjacent clips. Keep the unaffected clips on other tracks fixed.
- Add a track menu for output state and removal. Require explicit confirmation for populated rows by default. Allow disabling that warning in preferences. Save removal across reopen and collaboration.
- Scroll the hovered bar with the wheel. Use proximity to reveal the overlay bars and leave the lane usable outside that area. Keep cursor-relative zoom elsewhere.

## Iteration 3 — Export and integration

- Provide an Export panel with full mix, silent picture, audio and individual-track choices, an interchange format and destination selection. Show progress, failure, cancellation and completion. Validate the output with real clips, audio and overlays.
- Run automated interaction and data tests, desktop and Android builds, then inspect the lesson in the Windows editor. Record implementation decisions and limitations.

### Task 1: Local export engine

Implement the independent FFmpeg rendering engine and interchange writer in new files src/Animastory.Editor/TimelineExport*.cs and new tests only. The caller supplies immutable TimelineDocument snapshot and a resolver Func<MediaAsset,string> for asset paths. Provide internal enum ExportKind { Movie, SilentVideo, Audio, Interchange } and internal static TimelineExport.WriteAsync(TimelineDocument document, Func<MediaAsset,string> resolve, string destination, ExportKind kind, Guid? trackId, IProgress<double>? progress, CancellationToken cancellation). Movie is H.264 AAC MP4, silent video is H.264 MP4, audio is mixed PCM WAV. Interchange is a well-formed legacy FCP 7 xmeml XML for Resolve/Premiere with local file URLs, tracks, basic cuts and audio. Document interchange limitations. Honor disabled tracks, embedded sound, source trims, timeline gaps, positioning, scaling, opacity and still image layering. Export individual tracks, preserving timeline alignment. Handle missing assets, cancellation, spaces and Unicode paths. Do not silently overwrite the source or leave partial output on failure. Use real FFmpeg tests including a frame and audio validation. Test a read-only export of the local mathematics timeline from %LOCALAPPDATA%/Animastory/workspaces/math-quadratics/editing/timeline.json with its media directory, save resulting movie to D:/Projects/video/math-lesson/Animastory-export.mp4 if unused. The main implementer provides UI wiring and handles localization. No UI edits.

### Task 2: Script caret and transparent Markdown links

Implement the script part of iteration 1. Scope to EditorView.Links.cs, EditorView.Script.cs, EditorView.Narration.cs, EditorView.cs (only script binding and link sections), StoryboardDocument.cs, WorkspaceFolders.cs, other script-specific files and tests. Preserve unrelated edits. Show link strip from clicked/caret text only, not hover. Collapse its height outside a linked range. No automatic linking by text selection plus timeline click. Keep explicit menu range linking. Represent links explicitly in editable Markdown Source and script.md, preserving plain preview, synchronized positions, overlapping links, legacy projects, formatting and spoken text. Use compact Markdown range references or similar, document syntax and test round trips. Split general toolbar buttons from Markdown with a divider, remove card radius and outer padding. Click mode button cycles, double-click or hold opens direct menu. Controller removes TimelineEditor.ExplicitClipSelected event/raise, owns global disabled style and translations, inform controller of needed new keys. Update ScriptLinkScenarios and add targeted tests. Do not edit TimelineEditor*, media, export, resources or other parts of workspace layout. Commit only scoped files, no push.

## Integration results

1. On Windows, verified the lesson in Media, Script, Export and the wide viewer. The second paragraph displayed three links. Its video action selected the clip and jumped to 00:12.06. The transport is square-cornered and project-based. Android keeps its Video page for editing, with desktop FFmpeg export currently unavailable there.
2. Verified multi-selection, rectangle selection from the left gutter, Escape, preview before drop, overwrite with source continuity, bounded edge recovery, scroll-axis targeting, and track deletion with cancel, confirmation, and preference bypass. Removing a primary track persists across replica exchange and reopen. A later import recreates a compatible lane if needed.
3. Built Windows and Android, passed 101 unit cases and 36 interaction scenarios, plus a separate test with real narration. Rendered the full 196 s lesson using real project media. The first export had black frames at 111.4 and 126.9 s. The final renderer gates each overlay on integer frame indices. Full decode and FFmpeg blackdetect found no black interval in the final 5,880 frames. Audio was AAC and video H.264. A separate synthetic test verifies exact colors before, during and after a decimal-time cut and an intentional gap.

Export needs an unused output path. Large projects render in groups of approximately 24 inputs, with intermediate H.264 and PCM files and a final stream copy of video. Many simultaneous layers can exceed the batch size. XML is a local-path cut list with no effects or transform transfer and has not been opened in an external NLE. Russian and English cover new controls. Other catalogs have English fallback for new strings.
