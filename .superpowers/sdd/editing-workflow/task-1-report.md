# Task 1 — Local delivery engine

## Implementation

`TimelineExport.WriteAsync` renders immutable timeline snapshots through FFmpeg using argument lists, a 1280×720 black canvas at 30 fps, track-ordered video overlays, source trimming, aspect-fit scaling, normalized position and opacity, and delayed, mixed audio including embedded sound. Disabled tracks are omitted; a chosen track keeps its original placement and the full timeline duration. Movie uses H.264/AAC MP4, silent video uses H.264 MP4, and audio uses PCM WAV. The interchange writer emits FCP 7 xmeml v4 with frame-rounded cuts, local file URLs, video tracks, audio tracks, and embedded audio on separate tracks. FFmpeg must be installed and available on PATH.

The writer validates selected media and rejects a destination equal to any resolved source path. It writes a uniquely named temporary file in the destination directory, atomically moves the completed result into place, cleans up on errors or cancellation, and kills FFmpeg on cancellation. Existing non-source destinations are replaced only after successful output. Progress comes from FFmpeg output times.

## Interchange limitations

Transforms, opacity, effects, exact subframe timing, and independent embedded-audio routing are not represented. Time is rounded to 30 fps; stills are referenced as media. XML was checked for well-formedness and file URLs, but was not imported into Resolve or Premiere, so application compatibility is not verified.

## Verification

- `dotnet test tests/Animastory.Tests/Animastory.Tests.csproj --no-restore --filter FullyQualifiedName~TimelineExportTests -v:q`: passed two tests after the final interchange metadata edit; the synthetic test invokes real FFmpeg and validates a black gap, red/blue opacity composition, audible PCM samples, solo and disabled tracks, Unicode paths, interchange XML, missing media, source protection, and pre-cancellation.
- `ANIMASTORY_TEST_LESSON=1 dotnet test ... --no-build --filter FullyQualifiedName~ExportLocalLessonWhenRequested -v:n`: passed using read-only mathematics lesson media. Output: `D:/Projects/video/math-lesson/Animastory-export.mp4` (destination was unused). FFprobe: H.264 1280×720 30 fps, AAC, duration 196 seconds; video and audio decoded at 20 seconds.
- Final test build succeeded after the concurrent UI wiring was completed.

## Self-review and concerns

FFmpeg opens an input per clip in one process. The real lesson peaked at approximately 2.5 GB working set; larger projects can exhaust memory or exceed Windows command-line limits. A segmented renderer that renders bounded time intervals and concatenates them, with progress aggregated across segments, would bound active inputs and reduce command length. Tests do not exercise cancellation after the process has started, all edge cases of trimming, or a full editor import of the XML. Frame quantization and differing source frame rates can shift cut boundaries by a frame. The implementation uses lexical source path comparison, not filesystem identity resolution; hard-linked or aliased paths are not explicitly detected (the final rename replaces the directory entry). No UI or timeline files were edited for this task.

