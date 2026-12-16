# Interactive editing in Animastory

## Inspector

With Inspector open, click or tap a visible video or image to select it in the preview.
The pivot starts at 50%, 50%. The bottom-left corner is 0%, 0% and the top-right
corner is 100%, 100%. Saved files retain their original centre-relative offset format.

| Tool | Key | Gesture |
| --- | --- | --- |
| Move | W | Drag the centre freely, or use one arrow for a single axis. |
| Rotate | E | Drag around the ring. Drag sideways from its centre for finer control. |
| Scale | R | Red changes width, green changes height. Drag a corner or the centre to keep the current proportions. |

Scale X and Scale Y can also be edited separately in the inspector. Their axes rotate
with the layer. The rotation grip shows the angle. Move always uses the screen axes.
On phones the active tool's values appear first in the inspector. The controls have
larger touch targets and turn inward at the picture edge. On thin layers the
coloured tips move away from the white corners so you can grab either one.
Dragging the rotation ring into its centre holds the last angle until you leave the centre.
A completed drag is a single edit. Undo during a transform or timing preview
cancels the drag and leaves earlier edits intact. Escape also cancels it on desktop.

## Timeline and panels

- On a phone, tap a clip first. Drag its middle to move it or use either blue
  grip to trim it. Swipe another clip or empty space to scroll the timeline.
  Hold near the left or right edge while dragging to move through a longer edit.
- The white line and timecode indicate an exact snap. When moving a clip between
  tracks with the magnet on, up to 8 logical pixels of sideways finger movement
  keep its original start time. Turn the magnet off for smaller adjustments.
- Red in the drag preview marks the part of a destination clip that will be
  overwritten. Undo during a drag cancels the preview. After release, Undo
  restores the entire edit, including trimmed or split neighbours.
- The ruler scrubs through output frames at 30 fps. A right trim previews the
  last frame inside the edited clip.
- Drag a timing label for a non-destructive preview. Releasing commits the edit.
  The magnet snaps to nearby edges on the target track. Its state is remembered.
- The toolbar has controls for import, track creation, splitting, trimming to the playhead
  and removal. Undo and redo live on the bottom workspace bar. Use Ctrl+Z to undo
  and Ctrl+Shift+Z or Ctrl+Y to redo by default.
  The history holds up to 500 local changes during the editing session.
- Paused seeks publish decoded video frames and image overlays together. When exact
  extraction fails the editor falls back to the live decoder.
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
- `CoherentVideoLayers` checks that two decoders publish the same paused position together.
- `MobileHistoryBar` checks eight phone widths and undo across workspace tabs.
- `TouchTimeline` checks both grips, finger snapping, edge panning and normal swipes.
- `TimelineGestureHistory` checks track selection, overwrites, cancellation and trim history with touch and mouse input.
- `WorkspaceStress` checks the settings gear from the script and the project picker at two window sizes.
- `ScrollbarGestures` checks both axes, hit areas, wheel direction and contraction.
- `ProjectSaving` checks local and linked saves, a write failure and reconnection to a peer.
- `RealVlcFrames` runs separately with the native decoder and FFmpeg reference frames.
