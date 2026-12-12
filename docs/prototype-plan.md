# Animastory collaborative prototype

## Goal

Two Avalonia clients edit one Markdown script on [Animastory Server](https://github.com/vertoker/animastory-server). Each client can link a clip card to a word or phrase. Inserting text before the selection preserves the link. Deleting its text keeps the clip card and marks it as unlinked.

## Architecture

- A common .NET 10 editor serves the desktop and Android hosts. AvaloniaEdit handles input and Markdig parses Markdown. Live Preview formats headings and emphasis in place and reveals their delimiters on the active line. Source and Reading use the same text.
- The prototype identifies clips by UUID and stores their titles and original quotes in a shared map. Bit.Bcrdt relative positions keep clip endpoints attached to the original characters through concurrent edits. The text itself stays Unicode Markdown.
- A server origin, a project ID and an access token open the collaborative document over WebSocket. Use HTTPS for remote origins or loopback HTTP through an SSH tunnel during development.

## Acceptance checks

- Confirm Source, Live Preview and Reading on the desktop and Android builds.
- Edit the same document from separate replicas. Verify that online and disconnected edits converge, with the clip still linked to its word.
- Preserve UTF-8 round trips across scripts, combining marks, emoji and non-ASCII clip names.
- Reconnect to the Linux test server after a restart and retrieve the saved document.

## Next milestone

Publish a ZIP containing `script.md`, `project.json` and ordinary media files. Add visual speech controls that map to SSML in the speech adapter.
## Layout reference

The [community video editor reference](https://www.figma.com/design/Hj7uLiQ7loX1T2yvgk1XjC/AI-Based-Video-Editing-Software--Community-?node-id=243-7) informs the desktop work areas: a script and media panel, a preview, and an editing area below. On phones, use top-level Script, Media, and Edit tabs. Edit puts the preview above the clip list. Use green accents, text labels, and controls tied to the current workflow. The next media milestone adds actual video playback, trimming, track controls, and timed placement.
The reference also informs the media library and later tools. Group project imports, stock video, images and audio under Media; offer text overlays, subtitles, transcripts and stickers where they are used. Place upload, device import and capture in the media workflow, and export in the project toolbar. Add transport controls, a time ruler, track controls and timeline zoom once the real timeline is available.

## Desktop window follow-up

After functional verification, refine the two supplied visual references into an original start screen and editor layout. Tune responsive pane proportions and minimum window dimensions, round the outer corners where the platform supports them, and integrate accessible minimize, maximize/restore, and close controls. Preserve the green theme and keep controls tied to actual features.

## Mobile editing reference

Use the [mobile editor reference](https://www.figma.com/design/XPmC0vl5P3lmhHOY2bY4Tx/Video-editor-app--Community-?node-id=0-1) for interaction patterns. Keep the existing Animastory navigation and green accent.

- Keep Script, Media, and Edit at the top. In Edit, place a large video preview above a compact time ruler and a scrollable multitrack timeline.
- Use thumbnails on picture clips and waveforms on audio clips. The playhead should stay visible while scrolling or trimming.
- Show a short action row for the current selection. Use focused panels for crop and aspect ratio, speed, and text or color when those actions are supported. Show the effect on the preview and provide visible Apply and Cancel actions.
- Carry the current clip, playhead and text selection between tabs. Keep touch targets readable and give each tool an English label or a clear accessible name.

Test editing, playback and sync first. Refine panel proportions and visual details once those behaviors work on a physical phone.

## Playback and timeline milestone

- Start with one video lane and one independent audio lane. Import local video and audio, append to the relevant lane, and support seeking, play and pause, moving, splitting, trimming, and removal. Show frames from the imported video and peak envelopes from decoded audio.
- Store the timeline projection as versioned UTF-8 JSON with integer millisecond times. Keep source media in separate files. The timeline is available offline and scoped to the current workspace or connected project.
- Use Android's media APIs for playback and analysis. On desktop use LibVLC for playback and FFmpeg for thumbnails and audio analysis. Verify source offsets, overlapping audio, and persistence with tests, then run import, edit, and playback on the USB-connected Android device.

### Optional project synchronization

Open and edit existing or new workspaces on the device. Connecting a workspace to an optional server links its local replica to the collaborative project. The link can be activated again after editing offline. The script and text-linked clips use the same local replica before and after the link.

Timeline changes and the media catalog use separate maps in the same project replica as the script. Edits to different clips merge independently. Concurrent changes to the same clip use the replica's deterministic value, and removal wins over edits to that clip. Concurrent placements that overlap on a lane are displayed in requested start order, then by clip ID, with each following clip shifted just enough to play after the preceding one.

The media worker handles one source at a time behind the WebSocket updates. SHA-256 identifies immutable sources. Upload offsets and partial downloads survive a disconnect or restart. The client can edit the script and place clips as soon as their descriptions arrive. Playback and preview generation use the verified local media files. Disconnecting leaves the full local workspace editable.

### Session and history

The session panel uses live awareness for each connected editor's display name, device, and active workspace area. The project keeps a separate durable history of script changes, links, media imports, and timeline actions. Action IDs keep concurrent entries independent. Offline entries join the shared history on reconnect. Author fields are client-supplied display labels within the server's shared-token trust model.
