# Editing a real lesson

Use one local workspace, `math-quadratics`. Generated media, voice weights and personal projects stay outside Git.

1. Browse media in half of the workspace. Check searching, sorting, scrubbing thumbnails and selecting a file without moving the playhead.
2. Exercise copy, paste, duplicate, arrow navigation and local save in the timeline. Check context menu parity and text field focus.
3. Link several timeline clips to overlapping script selections. Check paragraph hover, jump, unlink and reopen.
4. Edit a narrated lesson using real source clips, independently positioned graphics, timing and a music bed. Exercise local speech generation with stress marks and pauses.
5. Inspect the result with mouse and keyboard on the desktop, fix interaction failures and reopen the saved project. Compare the rendered lesson against its intended timing and media.

## Observations from the five passes

1. The script list competed with media for space. The library now occupies half the desktop workspace and shows searchable, sortable tiles. Hovering displays cached frames immediately. After 130 ms at a position, the desktop backend requests a more precise thumbnail. Leaving the tile cancels the request. Selection shows source details without seeking the timeline.
2. A pasted clip could leave only a sliver on screen. Copy, paste and duplicate now reveal the inserted clip on the target track. Checked context actions, Ctrl+C/V/D/S and arrows with the timeline focused. Text editing retains its own clipboard shortcuts.
3. The first version of the link overlay intercepted clicks on text. Moved the controls above the text area. One paragraph can refer to a video, a positioned image and narration at once. Each link has its own jump and unlink actions. Older links without a clip ID can be removed but cannot identify a unique jump target.
4. Used 15 video scenes, eight positioned PNG layers, 15 Russian voice recordings and one music bed. The saved project has 39 clips on four tracks and 38 script links. Also selected a phrase with the mouse and generated a take from the speaker button. Removed the test take and temporary duplicates from the final cut.
5. Repeated underlines made a fully linked script hard to read. A margin mark now covers whole lines, leaving underlines for partial ranges. After reopening, the second paragraph showed V1, V2 and A1. Clicking V1 selected the intended clip and displayed the equation at 00:12.2. Checked all 39 source hashes. An external FFmpeg render from the saved timeline decoded for all 5,880 frames at 30 fps. Both streams ended at 196 seconds.

## Reproduce the local narration check on Windows

Create a Python environment and install Piper. Place `ru_RU-irina-medium.onnx` and its matching `.onnx.json` from the [Irina voice directory](https://huggingface.co/rhasspy/piper-voices/tree/main/ru/ru_RU/irina/medium) in `$env:LOCALAPPDATA/Animastory/voices`.

```powershell
$voice = "$env:LOCALAPPDATA/Animastory/voices/piper"
py -3.10 -m venv $voice
& "$voice/Scripts/python.exe" -m pip install piper-tts==1.9.1
& "$voice/Scripts/python.exe" -B tests/test_narrate.py
```

In Script, select a passage and click the speaker. The editor places the recording at the playhead on a free audio track and links it if the selection text is still valid. Combining acute accents (U+0301) pass through to the model. An ellipsis between phrases inserts half a second of silence. The same synthesis is available through `tools/narrate.py input.txt output.wav`.

## Automated checks

Use FFmpeg and ffprobe on PATH. For the native frame check, point `ANIMASTORY_VLC_DIR` at the absolute path to the desktop build's `libvlc/win-x64` directory. The two optional scenarios use real local dependencies.

```powershell
dotnet test tests/Animastory.Tests
dotnet run --project tests/Animastory.InteractionLoad
dotnet run --project tests/Animastory.InteractionLoad -- RealNarration
dotnet run --project tests/Animastory.InteractionLoad -- RealVlcFrames
```

The standard interaction run included 1,200 clips with scrolling, zooming and selection, plus cross-track drag and invalid-drop checks. The interactive lesson pass ran on Windows. Android was build-checked only.
