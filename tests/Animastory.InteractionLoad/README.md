# Headless interaction load tests

Run with the .NET 10 SDK:

```powershell
dotnet run --project tests/Animastory.InteractionLoad
dotnet run --project tests/Animastory.InteractionLoad -- TimelineDrag
```

The optional argument selects one scenario. The parent starts a separate child with a 120-second watchdog and a temporary application data directory. The child clears inherited project, server and profiling environment variables. Avalonia Headless and Skia render actual windows and route synthetic input without moving the system pointer or interacting with the user's projects. Each run deletes its temporary directory.

The timeline scenarios exercise 1,200 repeated clicks, a captured ruler drag, focus, right-click context and a seeded sequence of 1,100 selections with 11 zoom changes over 144 clips on four lanes. The drag scenario performs 100 successful cross-track moves with 400 intermediate pointer movements and ten cancelled or invalid drops. It also checks snapping, incompatible lanes, Escape, lost capture, an outside drop, touch movement, zoom and scroll, concurrent changes and reopening the project. Inspector and Markdown scenarios exercise routed interactions and persistence. The workspace scenario checks 1,000 tab changes and scrolls a list containing 12 additional project cards with real wheel events and hit testing. Scenario counts and timing are printed to the console.

Additional scenarios exercise selecting and editing during playback, ordered persistence of pending Inspector changes before Split, rapid repeated commands, source offsets and clip boundaries. A long-project scenario uses 1,200 clips on 12 tracks, 135 routed wheel events, 200 zoom changes, 1,000 selections and 12 timed drags on a distant viewport. It checks the canvas width cap, zoom anchoring, project switching and reopening. Playback seek tests use a fake transport to verify decoder reuse and source positions.

Script history scenarios cover composite formatting, undo, redo and persistence. Project-opening scenarios exercise cancellation, continued editing, retry and recovery from a locked project, including project-list scrolling.

This suite runs a headless desktop layout with a fake media backend. It does not measure video decoding, physical hardware or operating-system window behavior. The optional `ANIMASTORY_INTERACTION_SCREENSHOT` environment variable saves a drag preview image to an explicit local path for visual review. Set `ANIMASTORY_INTERACTION_SCREENSHOTS` to a directory to save workspace screenshots.

The opt-in Windows decoder regression uses the real desktop backend, LibVLC and FFmpeg. Set `ANIMASTORY_VLC_DIR` to the absolute directory containing `libvlc.dll` and put `ffmpeg.exe` on `PATH`, then run `dotnet run --project tests/Animastory.InteractionLoad -- RealVlcFrames`. The test generates two temporary three-second H.264 videos and compares stills to all 90 independently decoded reference frames. It checks seven targets both in the displayed bitmap and in the rendered window, including single and double seeks, a seek before the player is ready, sustained scrubbing and the last frame. It verifies file replacement, 12 additional burst samples and resumed playback. It also exercises VLC-only paused seeking, checks the resumed frame and playback position, and fails if the child process reports a decoder `get_buffer` failure. It requires the nearest still reference frame to be within one frame of the requested position, requires the exact last frame at the end and also checks a sampled RGB error threshold. Two negative controls check that distant frames are distinguishable. Set `ANIMASTORY_VLC_FAILURE_DIR` to an explicit directory to keep failure images. This synthetic headless test does not replace testing real footage or physical devices.
