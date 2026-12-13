# Playback load measurements

These are opt-in measurements of real editor clients connected through HTTPS. Results will vary with device and codec. The isolated test project contained 360 two-second clips over 120 seconds on three simultaneous video and three audio tracks. The 24 unique inputs comprised twelve generated 720p30 H.264/AAC videos with motion and timecodes and twelve quiet WAVs, totaling 24.9 MiB. Both clients had every input and generated preview ready before each measurement. Each 45-second run began at zero. A separate connected observer edited script at +12 seconds and a distant clip transform at +25 seconds. The Windows client received both changes. Two edits from Android also reached Windows. A second client downloaded all 24 files and verified their SHA-256 hashes.

The weighted FPS below counts unique frames of the **top visible video layer** rendered by the preview. It does not measure the other layers' frame rates. Gap maxima include initial and trailing frame waits. UI gaps are observed dispatcher-tick delays. Playback errors are reported by the instrumented backend. The audio count records transports observed advancing. Audible quality requires separate testing. RSS was sampled once per second on Windows and approximately every ten seconds using Android `dumpsys meminfo`. These samples can miss short-lived peaks. Android timestamps were approximately 1.8 seconds behind the Windows clock. The shared launch schedule used the host clock.

| Iteration | Client | FPS | Worst frame gap | Worst UI gap | Frame / UI gaps >250 ms | Sampled peak RSS | Playback errors |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1: baseline | Windows | 12.34 | 1689 ms | 1598 ms | 19 / 16 | 708.2 MiB | 0 |
| 1: baseline | Android | 10.98 | 1811 ms | 1686 ms | 23 / 22 | 719.1 MiB | 0 |
| 2: asynchronous media cleanup | Windows | 27.69 | 227 ms | 149 ms | 0 / 0 | 952.6 MiB | 0 |
| 2: asynchronous media cleanup | Android | 17.70 | 410 ms | 258 ms | 17 / 1 | 739.0 MiB | 0 |
| 3: indexed, virtualized timeline and bounded media cleanup | Windows | 28.03 | 211 ms | 138 ms | 0 / 0 | 738.1 MiB | 0 |
| 3: indexed, virtualized timeline and bounded media cleanup | Android | 22.79 | 399 ms | 203 ms | 9 / 0 | 731.9 MiB | 0 |

All three video and audio transports were active in the final run and all three audio transports were observed advancing. In iteration 1, some intervals had no observed audio advancement. In iterations 2 and 3 none did. Following iteration 3, 36 rapid Windows seeks followed by pause and resume advanced to the intended region. The profile recorded top-layer frames and three advancing audio transports. It did not independently verify decoded frames from every video layer after the seeks.

After the 45-second third run, Windows RSS was 563.8 MiB immediately after pause. Android RSS was 667.3 MiB and PSS 570.4 MiB 15 seconds after pause. Processes were restarted between runs and preview warmup was observed without timing it, which limits the memory comparison. The first run exposed long clip-transition stalls. The second reduced these but temporarily increased Windows RSS. The third reduced that sampled peak, while Android still showed frame gaps above 250 ms.

The range-index microbenchmark (`tests/Animastory.TimelineIndexBench`) compares 20,000 pairs of range and boundary queries against an equivalent linear scan. On this Windows machine, the indexed/linear timings were 20.67/154.87 ms for 360 clips and 15.28/1715.26 ms for 6000 clips. Cold index construction was 12.63/4.88 ms respectively. The first result includes JIT warmup. These timings are local indicative measurements.

## Open-film supplement

A separate 120-second project used 360 clips on three video and three audio tracks. The source was the animated film [Big Buck Bunny](https://peach.blender.org/), © 2008 Blender Foundation, licensed under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). The [30-second 480p sample](https://github.com/bower-media-samples/big-buck-bunny-480p-30s) supplied the test excerpts. The three video assets were H.264 at 854 × 480 and 24 fps. Three separate WAV assets contained excerpts of the soundtrack. All six distinct files and SHA-256 hashes were verified by a second client. This workload is separate from the 720p30 synthetic comparison above.

| Client | Weighted top-layer FPS | Worst frame gap | Worst UI gap | Frame / UI gaps >250 ms | Sampled peak RSS | Playback errors |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Windows | 22.53 | 231 ms | 145 ms | 0 / 0 | 550.2 MiB | 0 |
| Android | 19.87 | 324 ms | 144 ms | 15 / 0 | 582.6 MiB | 0 |

Windows RSS was sampled once per second and Android RSS approximately every 20 seconds. The latter can miss short spikes. Both clients observed three progressing audio transports. The independent observer sent script changes at +12 and +60 seconds and a distant clip transform at +25 seconds. Windows received all three. Both script changes were visible on Android. Android receipt of the transform was not separately verified.

A separate visual check of the synthetic timecodes around timeline position 20.5 seconds showed source 10 at 0.067 seconds while both picture-in-picture sources showed 0.000 seconds. The expected local position was approximately 0.5 seconds. This is an unresolved frame-position discrepancy. The FPS and transport counters alone do not establish that every layer displays the correct frame or remains synchronized.

## Desktop seek bursts

An isolated Windows editor project with 26 clips and generated MP4/WAV media was used to compare 79 IPC seek requests, including playing and paused bursts. Before reusing a decoder for adjacent clips of the same asset, mean and maximum IPC response times were 17 and 61.3 ms. After reuse they were 1.84 and 16.5 ms. The largest observed video-frame gap fell from 472.6 to 97.4 ms. These individual local runs measure command response. Time to display the requested picture is measured separately. Both measurements predate the exact-still change.

VLC sometimes retained an incorrect paused frame after rapid seeks even though command handling had completed. On desktop, a burst now requests a bounded asynchronous FFmpeg still once seeking stops, with VLC retained as a fallback. Two independent runs of the opt-in real-backend frame test (`tests/Animastory.InteractionLoad`) each passed 12 frame comparisons across six targets, sampled after approximately 0.5 and 2.5 seconds. A burst immediately followed by Play also resumed new frames without a late still replacing playback. Coverage is limited to this fixture and the desktop FFmpeg path. One headless run logged an intermittent H.264 `get_buffer failed`; later investigation is described below.

A later visual check reproduced corruption after a backward seek near 5.9 seconds in the earlier version. Desktop paused video now requests an FFmpeg still for individual seeks as well as scrubbing. A single worker displays intermediate results while continuing toward the latest requested position. Playback resumes through VLC at that position, and VLC remains the fallback if extraction fails. If a seek near the end returns no frame, FFmpeg retries using a bounded window beginning 250 ms before the target, with a 300 ms input limit, and selects the last decoded frame. These changes apply to the desktop FFmpeg path. Other platforms continue to use VLC for paused frames.

Two native Windows runs on copies of the test project showed the expected source frame at 2.600 seconds after seeking from timeline 7.7 to 5.6 seconds, a clean frame at source 2.900 seconds after seeking to 5.9 seconds, and the expected 2.600-second frame after 12 rapid jumps. Two runs of the extended headless test also passed. Both headless logs included intermittent H.264 `get_buffer failed` messages from LibVLC.

A Windows VLC-only fallback test reproduced these buffer errors after clearing a player following repeated paused seeks. Disabling avcodec direct rendering for video callbacks eliminated them in three runs, including resumed playback with a reference-frame check. A control run without the option detected the error during teardown. VLC 3's [direct-rendering buffer allocation](https://github.com/videolan/vlc/blob/3.0.x/modules/codec/avcodec/video.c) can fail when no output picture is available, while [decoder teardown cancels the video output](https://github.com/videolan/vlc/blob/3.0.x/src/input/decoder.c). This supports teardown as the trigger observed here. It does not establish that every historical buffer error had that cause, or that it caused the incorrect paused frame described above. The option applies to callback video surfaces and leaves hardware decoder selection and decoder thread count unchanged.
