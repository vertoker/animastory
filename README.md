# AnimaStory

An open-source, script-first editor for storyboards and animatics. Edit Markdown in Source, Live Preview or Reading mode, link clips to script text, and build a local video and audio timeline.

## Run

Install the .NET 10 SDK. On desktop, install FFmpeg and add `ffmpeg` and `ffprobe` to `PATH`. Windows builds include LibVLC. Install LibVLC separately on other desktops.

```sh
dotnet run --project src/AnimaStory
```

Use **Account → Profile → Open local** to open or create a workspace by its project ID. The editor remembers the last workspace. Type Markdown, select a word, enter a clip name and choose **Link selection**. The local project stores the script and links, the timeline as UTF-8 `timeline.json`, and the imported source files separately.

Use **Import** in **Video** to add media. Use **+ Track** to add video or audio tracks. In **Media**, select an asset and choose **Add to timeline** to place it at the playhead on a compatible track. **Clip actions** can move a clip to another track or split, trim or remove it. On Android, scroll the tracks below the preview. The previous and next clip buttons jump between clip starts. The uppermost active video fills the preview while audio from all active clips plays together. The editor reads existing version 1 timelines and saves version 2 with separate track definitions.

For collaboration, start [AnimaStory Server](https://github.com/vertoker/animastory-server) and use **Account → Server → Link server** with the same project ID on both devices, plus the server address and token. The active link reconnects after network outages. To link an offline workspace after restarting the app, use **Link server** again. The script, clip links and timeline synchronize first. Source files transfer in the background, resume after a disconnect, and are verified before playback. Imported files stay in the project library even when their last timeline clip is removed. Use the same editor version across devices for multitrack editing.

Open **Session → People** to see participants, their devices and connection status. **Session → History** shows project actions with author, device and time. It records script editing sessions, clip links, imports, and timeline actions. Offline entries become visible to other participants when the workspace reconnects. Set your display name in **Account → Profile**. Each instance uses a shared server access token, and display names are local preferences.

The Android host lives in `src/AnimaStory.Android` and uses the .NET Android workload. Build a debug APK with `dotnet build src/AnimaStory.Android -c Debug`. For a test server forwarded from the local computer, use `adb reverse` and enter the resulting loopback URL in the app.

Run `dotnet test tests/AnimaStory.Tests` for the script, clip and timeline tests. To test real connections, set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` and run `dotnet run --project tests/AnimaStory.Probe` against a running server. Pass `-- offline-link` to test linking a previously local project and publishing subsequent offline edits.

[Prototype plan](docs/prototype-plan.md)

## Command-line client

Run `dotnet run --project src/AnimaStory.Cli -- help` for the command list. It works against the same collaborative document as the desktop and Android clients, so automation can use it without controlling any windows.

Set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` in the environment. The CLI writes UTF-8 JSON to stdout and errors to stderr. Commands that edit text return the state observed by a separate server connection.
Set `ANIMASTORY_EDITOR_NAME` to identify CLI edits in project history.

```sh
dotnet run --project src/AnimaStory.Cli -- show demo
printf '%s\n' '# Scene one' | dotnet run --project src/AnimaStory.Cli -- append demo
printf '%s' 'Opening shot' | dotnet run --project src/AnimaStory.Cli -- replace demo 'Scene one'
dotnet run --project src/AnimaStory.Cli -- link demo 'Opening shot' 'opening.png'
```

Publish the Windows CLI with `dotnet publish src/AnimaStory.Cli -c Release -r win-x64 --self-contained true`.

## Desktop MCP

Start the CLI with the `mcp` argument using an MCP client's stdio transport. Use an absolute path to the built CLI, and set `ANIMASTORY_EDITOR_EXE` to let `editor_open` launch the visible app on Windows. The CLI connects to the running editor over a local named pipe restricted to the current OS user.

```json
{
  "command": "C:/AnimaStory/AnimaStory.Cli.exe",
  "args": ["mcp"],
  "env": {
    "ANIMASTORY_EDITOR_EXE": "C:/AnimaStory/AnimaStory.exe"
  }
}
```

Call `editor_state` to inspect the open project. Use `editor_open` with a project ID to open a local workspace. Script tools edit Markdown and attach links. Timeline tools add tracks, import a local path, place or move clips, seek and control playback. Mutating tools take the active project ID, so a tool call for one project cannot edit another after a workspace switch.

## USB sync test

Install the debug APK on a USB-connected Android device with debugging enabled. Forward the test server to `127.0.0.1:5089` on Windows, set `ANIMASTORY_URL=http://127.0.0.1:5089` and set `ANIMASTORY_TOKEN`. Publish the Windows CLI as above, then run `./tests/usb-sync.ps1` in PowerShell. The test creates a fresh project and checks edits in both directions and a shared clip link. It runs without opening the editor or using device input.

Run `./tests/usb-project-sync.ps1` with FFmpeg on `PATH` to verify a full project. Windows and Android each make a local edit and import a source before linking. The test checks live participants, simultaneous script edits, shared history, both media transfers, timeline edits, and disconnect and reconnect behavior.

For a public server, set `ANIMASTORY_URL` to its HTTPS origin and run `./tests/usb-project-sync.ps1 -DirectHttps`. ADB starts the test over USB. Windows and Android connect directly to the public HTTPS origin for all project data.
