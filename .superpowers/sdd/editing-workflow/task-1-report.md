# Task 1 — Local delivery engine

## Implementation

`TimelineExport.WriteAsync` renders immutable timeline snapshots through FFmpeg using argument lists, a 1280×720 black canvas at 30 fps, track-ordered video overlays, source trimming, aspect-fit scaling, normalized position and opacity, and delayed, mixed audio including embedded sound. Disabled tracks are omitted; a chosen track keeps its original placement and the full timeline duration. Movie uses H.264/AAC MP4, silent video uses H.264 MP4, and audio uses PCM WAV. The interchange writer emits FCP 7 xmeml v4 with frame-rounded cuts, local file URLs, video tracks, audio tracks, and embedded audio on separate tracks. FFmpeg must be installed and available on PATH.

The writer resolves only selected, enabled media and rejects existing destinations, including existing source paths and aliases. It writes a uniquely named temporary file in the destination directory, atomically moves the completed result into place, cleans up on errors or cancellation, and kills FFmpeg on cancellation. The final move does not overwrite an existing destination, including one created during rendering. Progress comes from FFmpeg output times.

## Interchange limitations

Transforms, opacity, effects, exact subframe timing, and independent embedded-audio routing are not represented. Time is rounded to 30 fps; stills are referenced as media. XML was checked for well-formedness and file URLs, but was not imported into Resolve or Premiere, so application compatibility is not verified.

## Verification

- `dotnet test tests/Animastory.Tests/Animastory.Tests.csproj --no-restore --filter FullyQualifiedName~TimelineExportTests -v:q`: passed four tests; the synthetic test invokes real FFmpeg and validates a black gap, red/blue opacity composition, audible PCM samples, solo and disabled tracks, Unicode paths, interchange XML, missing media, unselected offline assets, source protection, changing video and audio across trim offsets, cancellation after FFmpeg progress, and a competing destination created during rendering.
- `ANIMASTORY_TEST_LESSON=1 dotnet test ... --no-build --filter FullyQualifiedName~ExportLocalLessonWhenRequested -v:n`: passed using read-only mathematics lesson media. Output: `D:/Projects/video/math-lesson/Animastory-export.mp4` (destination was unused). FFprobe: H.264 1280×720 30 fps, AAC, duration 196 seconds; video and audio decoded at 20 seconds.
- A second real-lesson export using one decoder thread per input completed successfully to a temporary unused destination. FFprobe again reported 196 seconds of 1280×720 H.264 and AAC; observed peak FFmpeg working set was approximately 1.29 GB, compared with approximately 2.5 GB before the change. The temporary output was removed.

## Self-review and concerns

FFmpeg opens an input per clip in one process. The real lesson peaked at approximately 1.29 GB after limiting each input decoder to one thread; larger projects can exhaust memory or exceed Windows command-line limits. A segmented renderer that renders bounded time intervals and concatenates them, with progress aggregated across segments, would bound active inputs and reduce command length. Tests do not cover all edge cases of trimming or a full editor import of the XML. Frame quantization and differing source frame rates can shift cut boundaries by a frame. Existing destination paths are rejected rather than overwritten, so aliases to source files are protected without filesystem identity resolution. No UI or timeline files were edited for this task.


