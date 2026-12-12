# Animastory

The opt-in desktop timeline regression runs with `dotnet run --project tests/Animastory.TimelineLoad`. It opens an unfocused test window, creates a temporary local project with 500 clips and performs two passes of 300 seeks. It uses a fake media backend, reports UI dispatch latency and memory, and enforces a 60-second timeout and a 1 GiB memory limit. A graphical desktop and the .NET 10 SDK are required.

See the [iteration checklist](docs/iteration-checklist.md) for recent editor changes and their verification.

An open-source, script-first editor for storyboards and animatics. Edit Markdown in Source, Live Preview or Reading mode, link clips to script text, and build a local video and audio timeline.

## Run

Install the .NET 10 SDK. On desktop, install FFmpeg and add `ffmpeg` and `ffprobe` to `PATH`. Windows builds include LibVLC. Install LibVLC separately on other desktops.

```sh
dotnet run --project src/Animastory
```

The **Projects** screen opens at startup. Choose a project on the device, create one by its ID, or use **Open folder** for a project that has a `project.json` manifest. The folder button on the bottom dock closes the current project and returns to Projects. Type Markdown, select a word, enter a clip name and choose **Link selection**.

Choose a parent folder during creation or use **Account → Profile → Save to folder** for an existing project. The editor creates a subfolder named after the project ID. It contains `project.json`, UTF-8 `script.md`, `timeline.json`, `collaboration.bin`, and the verified source files in `media/`. The collaboration state preserves text anchors and history when the folder is opened on another device. Script and timeline files are readable snapshots of that state.

The editor uses a private working copy for playback and crash recovery and saves updates to the selected folder while editing, when moving to the background on Android, and when closing the project. On Android, the system picker grants access to the selected folder. The default private working directory is `/data/user/0/net.vertoker.animastory/files/Animastory/workspaces/`. A shared subfolder under Documents makes the files available in the Android file manager.

Open an existing folder by selecting its `project.json` manifest. The Projects screen reads the optional `metadata.json` file for the display name and cover image. Workspace folder IDs use portable ASCII names, while the display name and script support Unicode.

Use **Import** in **Video** to add media. Use **+ Track** to add video or audio tracks. In **Media**, select an asset and choose **Add to timeline** to place it at the playhead on a compatible track. **Clip actions** can move a clip to another track or split, trim or remove it. On Android, scroll the tracks below the preview. The previous and next clip buttons jump between clip starts. The uppermost active video fills the preview while audio from all active clips plays together. The editor reads existing version 1 timelines and saves version 2 with separate track definitions.

For collaboration, start [Animastory Server](https://github.com/vertoker/animastory-server) and use **Account → Server → Link server** with the same project ID on both devices, plus the server address and token. The active link reconnects after network outages. To link an offline workspace after restarting the app, use **Link server** again. The script, clip links and timeline synchronize first. Source files transfer in the background, resume after a disconnect, and are verified before playback. Imported files stay in the project library even when their last timeline clip is removed. Use the same editor version across devices for multitrack editing.

The bottom dock holds **Media**, **Script**, and **Video**, with **Account** on the left. **Inspector** shows the selected clip, its duration, source offset, and an editable timeline start. On desktop, select a video clip to change its scale, X/Y position, and opacity in the live 16:9 preview. Position is a percentage of the project frame measured from the center. Video layers underneath remain visible wherever the upper clip is transparent or has been moved or scaled away. **Reset** restores the selected clip's default transform and opacity. Account, Session, and Inspector share one panel.

Open **Session → People** to see participants, their devices and connection status. **Session → History** shows project actions with author, device and time. The graph branches when concurrent actions share a parent and joins after a later action observes both. Older entries without parent data appear in chronological order. Set your display name in **Account → Profile**. Each instance uses a shared server access token, and display names are local preferences.

The Android host lives in `src/Animastory.Android` and uses the .NET Android workload. Build a debug APK with `dotnet build src/Animastory.Android -c Debug`. For a test server forwarded from the local computer, use `adb reverse` and enter the resulting loopback URL in the app.

Run `dotnet test tests/Animastory.Tests` for the script, clip and timeline tests. To test real connections, set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` and run `dotnet run --project tests/Animastory.Probe` against a running server. Pass `-- offline-link` to test linking a previously local project and publishing subsequent offline edits.

[Prototype plan](docs/prototype-plan.md)

## Command-line client

Run `dotnet run --project src/Animastory.Cli -- help` for the command list. It works against the same collaborative document as the desktop and Android clients, so automation can use it without controlling any windows.

Set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` in the environment. The CLI writes UTF-8 JSON to stdout and errors to stderr. Commands that edit text return the state observed by a separate server connection.
Set `ANIMASTORY_EDITOR_NAME` to identify CLI edits in project history.

```sh
dotnet run --project src/Animastory.Cli -- show demo
printf '%s\n' '# Scene one' | dotnet run --project src/Animastory.Cli -- append demo
printf '%s' 'Opening shot' | dotnet run --project src/Animastory.Cli -- replace demo 'Scene one'
dotnet run --project src/Animastory.Cli -- link demo 'Opening shot' 'opening.png'
```

Publish the Windows CLI with `dotnet publish src/Animastory.Cli -c Release -r win-x64 --self-contained true`.

## Desktop MCP

Start the CLI with the `mcp` argument using an MCP client's stdio transport. Use an absolute path to the built CLI, and set `ANIMASTORY_EDITOR_EXE` to let `editor_open` launch the visible app on Windows. The CLI connects to the running editor over a local named pipe restricted to the current OS user.

```json
{
  "command": "C:/Animastory/Animastory.Cli.exe",
  "args": ["mcp"],
  "env": {
    "ANIMASTORY_EDITOR_EXE": "C:/Animastory/Animastory.exe"
  }
}
```

Call `editor_state` to inspect the open project. Use `editor_open` with a project ID to open a local workspace. Script tools edit Markdown and attach links. Timeline tools add tracks, import a local path, place or move clips, seek and control playback. Mutating tools take the active project ID, so a tool call for one project cannot edit another after a workspace switch.

Use `editor_link_server` with the active project ID to link that local project to the server configured in the desktop editor. The editor uses its own configured address and token. `editor_state` reports `linked`, `synced`, `connectedParticipants`, and `available` for each media asset. Use a separate project ID for integration tests.

## USB sync test

Install the debug APK on a USB-connected Android device with debugging enabled. Forward the test server to `127.0.0.1:5089` on Windows, set `ANIMASTORY_URL=http://127.0.0.1:5089` and set `ANIMASTORY_TOKEN`. Publish the Windows CLI as above, then run `./tests/usb-sync.ps1` in PowerShell. The test creates a fresh project and checks edits in both directions and a shared clip link. It runs without opening the editor or using device input.

Run `./tests/usb-project-sync.ps1` with FFmpeg on `PATH` to verify a full project. Windows and Android each make a local edit and import a source before linking. The test checks live participants, simultaneous script edits, shared history, both media transfers, timeline edits, and disconnect and reconnect behavior.

For a public server, set `ANIMASTORY_URL` to its HTTPS origin and run `./tests/usb-project-sync.ps1 -DirectHttps`. ADB starts the test over USB. Windows and Android connect directly to the public HTTPS origin for all project data.

## Interface languages

Select a language under **Settings → Interface**. The client ships 18 separate UTF-8 catalogs in `src/Animastory.Editor/Resources/Strings` and uses English when a translated string is still missing. Translators should preserve numbered placeholders such as `{0}` and the names of file formats and keyboard keys.

On desktop, **Settings → Input devices** offers Auto and 26 keyboard profiles. Auto reads the active input layout on Windows and uses the system locale on other platforms. A manual profile changes the geometry and legends in **Controls**. Select a key and modifiers to find shortcuts or use **Test input** to check what the editor receives.
