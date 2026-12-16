# Interactive editing in Animastory

## Inspector

With Inspector open, click or tap a visible video or image to select it in the preview.
The pivot starts at 50%, 50%. The bottom-left corner is 0%, 0% and the top-right
corner is 100%, 100%. Saved files retain their original centre-relative offset format.

| Tool | Key | Gesture |
| --- | --- | --- |
| Move | W | Drag the centre freely, or use one arrow for a single axis. |
| Rotate | E | Drag around the ring. Drag sideways from its centre for finer control. |
| Scale | R | Drag a corner or a coloured grip towards or away from the centre. |

On phones the controls have larger touch targets. Arrows turn inward at the edge of
the picture. Undo and redo are also available beside the tools when the inspector
covers the timeline. A drag is a single edit. Escape cancels an active drag on desktop.

## Timeline and panels

- Drag a timing label for a non-destructive preview. Releasing commits the edit.
  The magnet snaps to nearby edges on the target track. Its state is remembered.
- The toolbar has controls for import, track creation, splitting, trimming to the playhead
  and removal. Use Ctrl+Z to undo and Ctrl+Shift+Z or Ctrl+Y to redo by default.
  The history holds up to 500 local changes during the editing session.
- Paused seeks hold back the image overlay change until the requested video frame is ready.
- Expand Script or Media to work with the entire editor area. Restore with the same button,
  Escape or Android Back. On desktop click the settings gear again to return to the
  previous screen. The version is in Settings → Interface.

## Project saving

Settings → Saving controls checkpoints for the editor. Timed mode defaults to one
minute. Manual mode still supports Ctrl+S and saves pending changes on project close.
After each action mode flushes pending edits on the next save tick. Collaboration
continues in all modes and keeps its recovery journal.

A checkpoint saves the timeline projection and writes the linked folder if present.
The default backup policy keeps five earlier project states, spaced at least five
minutes apart. Set the limit to zero for unlimited retention, or turn off backups.
See [Recovering a project backup](project-recovery.md) for restoring a separate copy.

## Regression checks

The headless interaction suite covers the following scenarios without desktop input.

- `TransformHistory` checks transforms, undo and redo, the timing preview, split, snap and panel expansion.
- `PausedComposite` checks delayed frame delivery, reverse seeks and touch gestures at phone width.
- `WorkspaceStress` checks the settings gear from the script and the project picker at two window sizes.
- `ScrollbarGestures` checks both axes, hit areas, wheel direction and contraction.
- `ProjectSaving` checks local and linked saves, a write failure and reconnection to a peer.
- `RealVlcFrames` runs separately with the native decoder and FFmpeg reference frames.
