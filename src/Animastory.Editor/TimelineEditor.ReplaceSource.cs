namespace Animastory;

internal sealed partial class TimelineEditor
{
    internal event Action? SelectedClipSourceChanged;
    internal Func<IReadOnlyList<MediaAsset>, CancellationToken, Task<MediaAsset?>>? SelectReplacementSourceAsync { get; set; }

    private async Task ReplaceSelectedSourceAsync()
    {
        if (workspace is not { } source || selected is not Guid id || document.FindClip(id) is not { } original ||
            SelectReplacementSourceAsync is not { } choose || clipChangeInFlight) return;
        var cancellation = workspaceLifetime.Token;
        await RunTimelineActionAsync(async () =>
        {
            var candidates = source.Assets().Where(asset => TimelineDocument.CanReplaceSource(original, asset) && source.HasAsset(asset)).ToArray();
            if (await choose(candidates, cancellation) is not { } asset) return;
            cancellation.ThrowIfCancellationRequested();
            if (!source.HasAsset(asset)) throw new InvalidOperationException(EditorStrings.Get("Waiting for file"));
            Pause();
            var clip = await source.EditAsync(model => model.ReplaceSource(original, asset), cancellation,
                "Replaced clip source", asset.Name);
            cancellation.ThrowIfCancellationRequested();
            if (clip is null) throw new InvalidOperationException(EditorStrings.Get("The clip changed. Choose a source again."));
            if (position < clip.StartMs || position >= clip.EndMs) ShowClip(clip);
            else RefreshWorkspace(assetsChanged: false);
        });
    }
}
