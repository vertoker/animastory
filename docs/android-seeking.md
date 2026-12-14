# Android seek reproduction

This is a manual offline smoke test for the mobile Video workspace. Use an isolated emulator and a disposable project. Remove `.timeline-replica-v1` from a copied `editing` directory before opening the new project. This allows its legacy `timeline.json` to be imported.

## Setup

1. Start an Android x86-64 emulator with 16 KB pages. Confirm that `adb -s emulator-5554 shell getconf PAGE_SIZE` prints `16384`. Use the actual emulator serial in every adb command and install a Debug x64 APK.
2. Copy the `editing` directory of a local fixture into a new workspace ID under the app's `files/Animastory/workspaces`. Use `adb push` to `/data/local/tmp` followed by `adb shell run-as net.vertoker.animastory cp -r`. Remove `.timeline-replica-v1` from the copied editing directory before opening it. The fixture used here has a 3-second timestamped 30 fps video repeated at 3–6, 6–9, 9–12 seconds and beyond, and a WAV track. Open the new project and select Video.
3. For a different-source test, replace alternate video assets in a fresh fixture with a 3-second orange video. Update each asset filename, SHA-256, audio flag and media file consistently. Generate the second video with `ffmpeg -f lavfi -i color=c=orange:s=640x360:r=30:d=3 -c:v libx264 -pix_fmt yuv420p orange.mp4`. The test copy used A at 3–6 seconds, B at 6–9 seconds, A at 9–12 seconds, and so on.
4. For millisecond boundary checks, make a fresh copy with A at 3–6 seconds, B at 6–9 seconds and A at 9–12 seconds. Remove the other audio clips. Place two audio clips on the same track with starts at 5999 and 6001 milliseconds and lengths of 2 milliseconds. Give each clip a unique ID. Remove the copied migration marker before opening this project.

## Checks

- On the 1080 × 2400 emulator, zoom out three times in Video. In this layout the ruler origin is approximately x=190 and the scale is approximately 26.3 pixels per second. Tap the ruler at x=392, y=1695 for about 7.7 seconds, then x=337 for a displayed 5.6 seconds. The frame should be near source 2.6 seconds. The displayed time shows tenths of a second and touch coordinates cannot specify individual milliseconds. Repeat from around 5.9 seconds and make 14 alternating jumps across clip boundaries. Compare the image with an FFmpeg-extracted source frame, allowing for the touch position and frame duration.
- Drag the playhead in both directions across multiple clips. Play through the A-to-B boundary, pause in B and check the orange frame. Use Next Clip to reach 6.000 and 9.000 seconds and check the first frame of the corresponding video. Start playback, drag across multiple clips, let playback continue, then pause and check the frame against the displayed time.
- In the millisecond fixture select the audio track from before the first marker. Press Next Clip to navigate to 5999 milliseconds and check the last frame of A. Press Next Clip again to reach 6001 milliseconds and check the first frame of B. The audio clip starts supply the precise positions because the visible timer only shows tenths of a second.
- Capture screenshots with `adb -s emulator-5554 shell screencap -p /sdcard/seek.png` and pull them. Capture `adb -s emulator-5554 logcat -d` and `adb -s emulator-5554 shell dumpsys meminfo net.vertoker.animastory` before and after repeated seeks. Inspect the log for `get_buffer`, fatal exceptions and ANRs. Memory snapshots are not a leak test.

## Observed on 2026-12-13

The original APK showed source 0.033 seconds after the 7.7-to-5.6 gesture. The fixed APK showed source 2.633 seconds at the same touch position. The corresponding FFmpeg frame had the same timestamp and visual pattern. RGB bars remained in the expected order. Playing from approximately 5.6 seconds crossed into orange B at 8.7 seconds. Next Clip at 6.000 seconds displayed B and Next Clip at 9.000 seconds displayed A at source 0.000. A drag during playback across multiple clips followed by pause showed A near source 2.167 at displayed 17.1 seconds.

In the separate millisecond fixture, Next Clip on the audio track reached 5.999 seconds and displayed the last frame of A at source 2.967. The following Next Clip reached 6.001 seconds and displayed the orange B frame. The audio track marker positions establish the exact targets. The UI showed 5.9 and 6.0 because its timer displays tenths of a second.

There were no `get_buffer`, fatal exception or ANR matches in the captured log. PSS was 285049 KB before and 285614 KB after the 14 repeated jumps. After opening and exercising the second project it was 336014 KB. These short observations do not establish long-term memory behavior or cover every codec and device.

## Physical device observation on 2026-12-14

On a Redmi 2209116AG running Android 13 (ARM64, 4 KB pages), the signed Debug build installed over the existing app and launched. The installed APK matched the final signed APK by SHA-256. In a disposable A/B project, tapping from about 7.7 to 5.6 seconds showed source frame 2.633 seconds. Fourteen alternating jumps, swipes across boundaries, and a swipe during playback followed by pause showed the expected source. Next Clip at 6.000 seconds displayed orange B; at 9.000 seconds it displayed A at 0.000 seconds. In the separate audio-marker fixture, 5.999 seconds displayed A at 2.967 seconds and 6.001 seconds displayed B.

After installing the final icon build, the 7.7-to-5.6 gesture again displayed A at 2.633 seconds; a playback swipe followed by pause displayed B at 7.6 seconds. PSS was 291019 KB after initial warm-up, 301226 KB after 14 alternating jumps and 323977 KB after another 14 jumps, each sampled after five seconds. A later snapshot was 327176 KB. This short run showed an increase and cannot distinguish sustained growth from caching or establish a leak; longer profiling is needed. The available final-process log contained no `get_buffer` or fatal exception matches, and the available event log contained no app ANR event. These observations cover one device and a short session, not all codecs or long-term behavior.
