# Interactive editing and recovery

## Global constraints

Current master checkout, existing formats and sync must continue to work. All testing on disposable projects, no desktop input, windows or Computer Use. Controller handles ADB, catalog translations (send exact new English strings), integration builds, global timeline history, viewer gizmos, timing and cutting tools, scrollbar motion and panel expansion. Use source in English. Use "$HOME/.dotnet/dotnet.exe" with --no-restore and a private build configuration. Stage only owned files. No push by workers.

### Task 1: Project autosave and bounded text-only recovery

Implement settings and persistence in EditorView.Saving.cs, EditorView.Settings.cs, relevant EditorView.Projects.cs / workspace persistence files and dedicated new files. Minimize patches to EditorView.cs (only saving sections). Study Bullet Hero backup conventions in C:/Projects/bullet-hero/game/Assets as reference if available. Local user-visible project saves should default to timed 1 minute (configurable minutes). Other choices are off/manual and after each action. Preserve explicit Ctrl+S, dirty indicator, shutdown safety and active collaboration. Inspect actual flush behavior and folder-backed projects to avoid always writing every action in timed mode. Keep collaboration safety journals if essential and document. Provide optional per-project backups in backups/ in text files only, no media, storing previous saved state. Default enabled, maximum five, configurable, zero unlimited. Space snapshots sensibly over time. Make them usable to restore a broken project, providing a safe recovery workflow and documentation. Add meaningful automated tests in new files. Coordinate any modifications to shared code first. Write report in ignored path, never add to Git.

## Controller integration

1. Unify timeline undo and redo with script editing, flush pending changes before history navigation and group gestures. Keep simultaneous visual layers synchronized during paused seeks.
2. Inspector center 50/50 with positive Y upward, W/E/R preview move, rotation and scale, hit testing, drag previews, cancellable timing ghost. Magnet toggle and icon tools including split. Thin animated scrollbars, focus view for media and script.
3. Validate with unit and headless interactions and on a USB Android device using ADB. Iterate on observed problems before delivery.
