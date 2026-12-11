# AnimaStory collaborative prototype

## Goal

Two Avalonia clients edit one Markdown script on [AnimaStory Server](https://github.com/vertoker/animastory-server). Each client can link a clip card to a word or phrase. Inserting text before the selection preserves the link. Deleting its text keeps the clip card and marks it as unlinked.

## Architecture

- A common .NET 10 editor serves the desktop and Android hosts. AvaloniaEdit handles input and Markdig parses Markdown. Live Preview formats headings and emphasis in place and reveals their delimiters on the active line. Source and Reading use the same text.
- The prototype identifies clips by UUID and stores their titles and original quotes in a shared map. Bit.Bcrdt formatting marks carry their ranges through concurrent edits. The text itself stays Unicode Markdown.
- A server origin, a project ID and an access token open the collaborative document over WebSocket. Use HTTPS for remote origins or loopback HTTP through an SSH tunnel during development.

## Acceptance checks

- Confirm Source, Live Preview and Reading on the desktop and Android builds.
- Edit the same document from separate replicas. Verify that online and disconnected edits converge, with the clip still linked to its word.
- Preserve UTF-8 round trips across scripts, combining marks, emoji and non-ASCII clip names.
- Reconnect to the Linux test server after a restart and retrieve the saved document.

## Next milestone

Publish a ZIP containing `script.md`, `project.json` and ordinary media files. Extend clip cards to media playback and the timeline. Add visual speech controls that map to SSML in the speech adapter.

