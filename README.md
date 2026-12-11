# AnimaStory

An open-source, script-first editor for storyboards and animatics. This prototype provides a shared Markdown script, Source / Live Preview / Reading modes, and text-linked clip cards.

## Run

Install the .NET 10 SDK. Start [AnimaStory Server](https://github.com/vertoker/animastory-server), then run:

```sh
dotnet run --project src/AnimaStory
```

Open the same server and project ID in two clients. Type Markdown, select a word, enter a clip name and choose **Link selected text**. The prototype synchronizes clip metadata and text. Playback and media uploads are planned separately.

The Android host lives in `src/AnimaStory.Android` and uses the .NET Android workload. Build a debug APK with `dotnet build src/AnimaStory.Android -c Debug`. For a test server forwarded from the local computer, use `adb reverse` and enter the resulting loopback URL in the app.

Run `dotnet test tests/AnimaStory.Tests` for the text and clip tests. To test real connections, set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` and run `dotnet run --project tests/AnimaStory.Probe` against a running server.

[Prototype plan](docs/prototype-plan.md)

## Command-line client

Run `dotnet run --project src/AnimaStory.Cli -- help` for the command list. It works against the same collaborative document as the desktop and Android clients, so automation can use it without controlling any windows.

Set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN` in the environment. The CLI writes UTF-8 JSON to stdout and errors to stderr. Commands that edit text return the state observed by a separate server connection.

```sh
dotnet run --project src/AnimaStory.Cli -- show demo
printf '%s\n' '# Scene one' | dotnet run --project src/AnimaStory.Cli -- append demo
printf '%s' 'Opening shot' | dotnet run --project src/AnimaStory.Cli -- replace demo 'Scene one'
dotnet run --project src/AnimaStory.Cli -- link demo 'Opening shot' 'opening.png'
```

Publish the Windows CLI with `dotnet publish src/AnimaStory.Cli -c Release -r win-x64 --self-contained true`.

## USB sync test

Install the debug APK on a USB-connected Android device with debugging enabled. Forward the test server to `127.0.0.1:5089` on Windows, set `ANIMASTORY_URL=http://127.0.0.1:5089` and set `ANIMASTORY_TOKEN`. Publish the Windows CLI as above, then run `./tests/usb-sync.ps1` in PowerShell. The test creates a fresh project and checks edits in both directions and a shared clip link. It runs without opening the editor or using device input.
