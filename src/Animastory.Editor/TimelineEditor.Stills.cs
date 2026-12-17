using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Animastory;

internal sealed partial class TimelineEditor
{
    private readonly EditorNumberBox stillDuration = new()
    {
        Minimum = 0.001m, Maximum = 604800, Increment = 0.1m, FormatString = "0.###",
        Height = 31, MinHeight = 31, FontSize = 12, ShowButtonSpinner = false
    };
    private readonly StackPanel stillDurationFields = new() { Spacing = 6 };
    private Action? cancelDuration;

    private void BuildStillDuration()
    {
        var apply = EditorStrings.Button("Set");
        apply.MinHeight = 31; apply.FontSize = 12;
        Avalonia.Automation.AutomationProperties.SetName(stillDuration, "Image duration seconds");
        Avalonia.Automation.AutomationProperties.SetName(apply, "Set image duration");
        async Task CommitAsync()
        {
            if (inspectedClip is not { Asset.IsStill: true } clip || stillDuration.Value is not decimal seconds || workspace is not { } source) return;
            var length = (long)decimal.Round(seconds * 1000, 0, MidpointRounding.AwayFromZero);
            if (surface.TimingGhost is { } ghost && ghost.Id == clip.Id) length = ghost.LengthMs;
            surface.PreviewTiming(null);
            stillDuration.Value = length / 1000m;
            if (length == clip.LengthMs) return;
            await RunTimelineActionAsync(async () =>
            {
                var changed = await source.EditAsync(doc => doc.SetStillDuration(clip.Id, length), workspaceLifetime.Token, "Changed image duration");
                if (!changed) throw new InvalidOperationException("Choose an open time range for the image.");
                RefreshWorkspace(assetsChanged: false);
            });
            if (inspectedClip is { } current && current.Id == clip.Id) stillDuration.Value = current.LengthMs / 1000m;
        }
        apply.Click += async (_, _) => await CommitAsync();
        stillDuration.Submitted += () => _ = CommitAsync();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { stillDuration, apply } };
        Grid.SetColumn(apply, 1);
        var adjusting = false;
        stillDuration.ValueChanged += (_, e) =>
        {
            if (!adjusting || inspectedClip is not { Asset.IsStill: true } clip || e.NewValue is not decimal value) return;
            var track = document.TrackFor(clip);
            var requested = clip.StartMs + (long)Math.Round(value * 1000);
            var end = surface.Snap(track, requested, 0, clip.Id);
            surface.PreviewTiming(document.ResizeEdge(clip, false, end) with { TrackId = track });
        };
        stillDurationFields.Children.Add(NumericScrub.Label(EditorStrings.Label("Image duration · s", 11), stillDuration,
            0.1m, () => _ = CommitAsync(), started: () => { Pause(); adjusting = true; },
            completed: _ => { adjusting = false; surface.PreviewTiming(null); }, registerCancel: action => cancelDuration = action));
        stillDurationFields.Children.Add(row);
        inspectedFields.Children.Add(stillDurationFields);
    }
}
