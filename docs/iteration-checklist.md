# Animastory iteration checklist

## Editing

- [x] Use the same clip composition on Windows and Android. Keep the preview visible while Inspector is open on Android.
- [x] Apply scale, X/Y and opacity to the selected video clip as the controls change. Persist the transformation across reopening the project.
- [x] Scrub by dragging the time ruler with a mouse or a finger. Keep horizontal timeline scrolling available on the clip lanes.
- [x] Give the desktop script and video preview equal widths when Script opens. Keep the phone's full-width Script workspace and the bottom navigation.
- [x] Replace the clip-name and link fields with toolbar actions that link selected script text to a media item.
- [x] Provide Source, Live Preview and Reading, with a top icon toolbar and editable zoom percentage. Keep italic, bold and highlight separate. Mark clips linked to script with a dotted underline.
- [x] Render headings, both kinds of lists, nested tasks, pipe tables, Markdown and wiki links, and callouts. Support task toggling, table keyboard navigation, and the legacy fenced `ad-*` syntax.
- [x] Follow links to headings, local projects, Markdown notes in the selected project folder and web URLs. Keep the raw Markdown editable.

## Workspace

- [x] Provide shared script defaults and searchable, editable Windows shortcuts with conflict checks and per-command reset. Keep preferences local to each device.
- [x] Show Projects on startup. While a project is open, let the user dismiss Projects and resume at the same edit position.
- [x] Redesign Projects around the create action and project cards. Include an open-folder action per project. Android folder access follows the system picker's grants.
- [x] Review the Bullet Hero settings and editor. Apply grouped controls, conflict checks, forward-compatible preference defaults and atomic preference writes.
- [x] Replace inconsistent toolbar and transport glyphs with a shared editor icon set informed by the Bullet Hero assets.
- [x] Display the name Animastory. Preserve existing project and package identifiers for compatibility.
- [x] Use the Windows title area for working menus and system caption controls. Check minimize, restore and maximize through Windows window state.
- [x] Review Projects, Media, Script, Video, Settings, Account, Session and Inspector over three design rounds. Check pointer feedback, fast panel switching, mobile keyboard visibility and the time ruler while dragging.
- [x] Run a separate three-round Android review on the emulator. Keep the ruler accessible while tracks scroll, keep the tracks available when Inspector has no selection, and fit navigation and script tools on a 320 dp screen.

## Collaboration

- [x] Keep the bottom activity strip hidden when there is no exchange. Combine script and project metadata and identify media separately.
- [x] Open a compact activity view with direction, filename and the recorded media author and device. Keep older media entries readable when their origin is unknown.
- [x] Track document payload traffic and actual media transfers. Exclude presence updates and keepalive messages.
- [x] Verify the activity view with two clients on the local test server and confirm it returns to idle. The Android emulator downloaded a 28 MB video and showed its name, original author and Windows source device during the transfer.

## Verification and release

- [x] Compare Inspector on Windows and the physical Android phone over USB using two overlapping video layers.
- [x] Check ruler dragging on Windows and Android, and reopen the project on Android after saving a transform.
- [x] Open a linked Markdown note on Android and check script zoom on both platforms.
- [x] Check the final Projects cards, Settings, menu commands and icon alignment. Verify that a Windows project card opens its folder in Explorer.
- [x] Run the automated tests and build Windows, Android ARM64 and Android x86-64.
- [x] Check playback, touch scrubbing, scale, X/Y and opacity on the 16 KiB x86-64 AVD with Android's page-size compatibility mode disabled.

The local `Animastery_QA` AVD and the Redmi use 4 KiB pages. Use the Android 36 x86-64 **16 KB Page Size** system image for `Animastery_QA_16K` and confirm `adb shell getconf PAGE_SIZE` prints `16384`. Build with `dotnet build src/Animastory.Android -p:RuntimeIdentifier=android-x64` for the emulator or `-p:RuntimeIdentifier=android-arm64` for ARM64 devices. Install the signed APK with `adb install -r`.

The Android client uses `VideoLAN.LibVLC.Android` `3.7.0-beta` for 16 KiB ELF alignment. The prior 3.6.5 build triggers Android's compatibility warning. Check the signed APKs with `zipalign -c -P 16 4 <apk>` and verify the ELF LOAD segments as described in the [Android page-size guide](https://developer.android.com/guide/practices/page-sizes).

## Follow-ups from the reference projects

- Preserve stable IDs across script selection, timeline and Inspector. Keep interface state outside the portable project format.
- Keep media sources separate from their timeline placements and regenerate previews and waveforms from the originals. Import and export a versioned project folder or archive.
- Develop local undo and action history around collaborative edits. Use the Bullet Hero operation graph as a reference for navigation, checkpoints and memory limits.
- Track the original [prototype plan](prototype-plan.md) and its deployment acceptance checks, including public HTTPS and certificate renewal.
