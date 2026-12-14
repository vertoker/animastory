using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly WordHighlight speechHighlight = new();
    private readonly Dictionary<Guid, ClipLink> linkedAudio = [];
    private IReadOnlyList<ClipLink>? indexedLinks;
    private bool trackingSpeech;
    private long manualReadingUntil;
    private ClipLink? activePassage;
    private MediaAsset? activeRecording;
    private float[]? activePeaks;
    private SpokenWord[] spokenWords = [];
    private Task<NarrationTiming.Alignment?>? wordTimes;
    private bool timingReady;
    internal SimpleSegment? CurrentWord => speechHighlight.Word;

    private Button BuildSpeechButton()
    {
        var button = WorkspaceToolbar.DockButton("Follow spoken words", EditorIcons.Create(EditorIcon.SpeechCursor));
        WorkspaceToolbar.SetActive(button, settings.SpeechCursor);
        button.Click += (_, _) =>
        {
            settings.SpeechCursor = !settings.SpeechCursor;
            settings.Save();
            WorkspaceToolbar.SetActive(button, settings.SpeechCursor);
            UpdateSpeechCursor();
        };
        script.TextArea.TextView.BackgroundRenderers.Add(speechHighlight);
        void Reading() => manualReadingUntil = Environment.TickCount64 + TimelineEditor.ManualScrollDelay;
        script.AddHandler(PointerWheelChangedEvent, (_, _) => Reading(), RoutingStrategies.Tunnel);
        script.AddHandler(PointerPressedEvent, (_, _) => Reading(), RoutingStrategies.Tunnel);
        script.AddHandler(PointerReleasedEvent, (_, _) => Reading(), RoutingStrategies.Tunnel);
        script.AddHandler(PointerMovedEvent, (_, args) =>
        {
            if (args.GetCurrentPoint(script).Properties.IsLeftButtonPressed) Reading();
        }, RoutingStrategies.Tunnel);
        script.AddHandler(KeyDownEvent, (_, _) => Reading(), RoutingStrategies.Tunnel);
        timeline.PlayheadChanged += UpdateSpeechCursor;
        return button;
    }

    private void UpdateSpeechCursor()
    {
        if (!timeline.IsPlaying || !settings.SpeechCursor || section != WorkspaceSection.Script ||
            switching || binding is null)
        {
            trackingSpeech = false;
            ShowWord(null);
            return;
        }

        var started = !trackingSpeech;
        trackingSpeech = true;
        if (started) manualReadingUntil = 0;
        if (!ReferenceEquals(indexedLinks, clips))
        {
            indexedLinks = clips;
            linkedAudio.Clear();
            foreach (var link in clips)
                if (link.TimelineClipId is Guid id && link.Start.HasValue)
                    linkedAudio.TryAdd(id, link);
        }
        var audio = timeline.PlayingNarration(linkedAudio);
        if (audio is null) { ShowWord(null); return; }
        var passage = linkedAudio[audio.Id];
        var peaks = timeline.AudioPeaks(audio.Asset.FileName);
        if (passage != activePassage || activeRecording != audio.Asset)
        {
            activePassage = passage;
            activeRecording = audio.Asset;
            timingReady = false;
            wordTimes = audio.Asset.Sha256 is string hash ? NarrationTiming.ReadAsync(hash) : null;
            spokenWords = NarrationTiming.Map(passage.Quote, audio.Asset.DurationMs, null, peaks);
            activePeaks = peaks;
        }
        if (!timingReady && wordTimes is { IsCompletedSuccessfully: true, Result: { } alignment })
        {
            timingReady = true;
            spokenWords = NarrationTiming.Map(passage.Quote, audio.Asset.DurationMs, alignment, peaks);
        }
        else if (!timingReady && peaks != activePeaks)
        {
            activePeaks = peaks;
            spokenWords = NarrationTiming.Map(passage.Quote, audio.Asset.DurationMs, null, peaks);
        }

        if (NarrationTiming.At(spokenWords, audio.SourceTime(timeline.Position)) is not { } word)
        { ShowWord(null); return; }
        var offset = passage.Start!.Value + word.Offset;
        if (offset < 0 || offset > script.Document.TextLength - word.Length)
        { ShowWord(null); return; }
        if (scriptMode == ScriptMode.Source)
        {
            var projection = ScriptLinksMarkdown.Read(script.Text ?? "");
            var start = ScriptLinksMarkdown.SourceOffset(projection, offset);
            var end = ScriptLinksMarkdown.SourceOffset(projection, offset + word.Length);
            offset = start;
            word = word with { Length = end - start };
        }
        var segment = new SimpleSegment(offset, word.Length);
        ShowWord(segment);
        var view = script.TextArea.TextView;
        if (Environment.TickCount64 < manualReadingUntil || linkPointerDown || !view.VisualLinesValid ||
            !view.IsEffectivelyVisible || view.Bounds.Height <= 0) return;
        if (BackgroundGeometryBuilder.GetRectsForSegment(view, segment)
            .Any(r => r.Top >= 0 && r.Bottom <= view.Bounds.Height && r.Right > 0 && r.Left < view.Bounds.Width)) return;
        var location = script.Document.GetLocation(offset);
        script.ScrollTo(location.Line, location.Column);
    }

    private void ShowWord(SimpleSegment? word)
    {
        if (speechHighlight.Word.Equals(word)) return;
        speechHighlight.Word = word;
        script.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    private sealed class WordHighlight : IBackgroundRenderer
    {
        private static readonly IBrush Fill = Brush.Parse("#B142739B");
        private static readonly Pen Marker = new(EditorTheme.Accent, 2);
        public SimpleSegment? Word { get; set; }
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView view, DrawingContext context)
        {
            if (!view.VisualLinesValid || Word is not { } word || word.EndOffset > view.Document.TextLength) return;
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, word))
            {
                context.DrawRectangle(Fill, null, rect.Inflate(1), 3, 3);
                context.DrawLine(Marker, rect.BottomLeft, rect.BottomRight);
            }
        }
    }
}
