using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Bit.Bcrdt;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly Button syncActivity = EditorTheme.Button("", quiet: true);
    private readonly StackPanel syncDetails = new() { Spacing = 8, MinWidth = 240, MaxWidth = 360 };
    private WorkspaceTimeline? observedTransfers;
    private DocumentExchangeActivity? observedExchange;

    private void InitializeSyncActivity()
    {
        syncActivity.IsVisible = false;
        syncActivity.MinHeight = 32;
        syncActivity.Padding = new Thickness(12, 3);
        syncActivity.HorizontalContentAlignment = HorizontalAlignment.Left;
        syncActivity.HorizontalAlignment = HorizontalAlignment.Stretch;
        syncActivity.Flyout = new Flyout { Content = syncDetails };
        DockPanel.SetDock(syncActivity, Dock.Bottom);
    }

    private void ObserveTransfers(WorkspaceTimeline? timeline)
    {
        if (observedTransfers is not null) observedTransfers.TransferActivityChanged -= OnTransferActivityChanged;
        if (observedExchange is not null) observedExchange.Changed -= OnTransferActivityChanged;
        observedTransfers = timeline;
        observedExchange = connection?.ExchangeActivity;
        if (timeline is not null) timeline.TransferActivityChanged += OnTransferActivityChanged;
        if (observedExchange is not null) observedExchange.Changed += OnTransferActivityChanged;
        RefreshSyncActivity();
    }

    private void OnTransferActivityChanged() => Dispatcher.UIThread.Post(RefreshSyncActivity);

    private void RefreshSyncActivity()
    {
        var exchanging = connection?.Shared.ConnectionStatus == BcrdtConnectionStatus.Handshaking ||
            observedExchange?.Uploading == true || observedExchange?.Downloading == true;
        var media = observedTransfers?.ActiveTransfer;
        syncActivity.IsVisible = exchanging || media is not null;
        syncActivity.Content = EditorStrings.Get((exchanging, media is not null) switch
        {
            (true, true) => "Syncing script and metadata · Media transfer",
            (true, false) => "Syncing script and metadata…",
            (false, true) => media!.Uploading ? "Uploading media…" : "Downloading media…",
            _ => ""
        });
        ToolTip.SetTip(syncActivity, EditorStrings.Get("Sync activity"));
        syncDetails.Children.Clear();
        syncDetails.Children.Add(EditorStrings.Title("Sync activity", 16));
        if (exchanging)
        {
            syncDetails.Children.Add(EditorStrings.Title("Script and metadata", 13));
            var detail = observedExchange switch
            {
                { Uploading: true, Downloading: true } => "Sending and receiving project state",
                { Uploading: true } => "Sending project state",
                { Downloading: true } => "Receiving project state",
                _ => "Exchanging project state"
            };
            syncDetails.Children.Add(EditorStrings.Label(detail));
        }
        if (media is not null)
        {
            syncDetails.Children.Add(EditorStrings.Title(media.Uploading ? "Uploading media" : "Downloading media", 13));
            var file = EditorTheme.Label(media.Name);
            file.TextWrapping = TextWrapping.Wrap;
            syncDetails.Children.Add(file);
            var origin = new[] { media.AuthorName, media.AuthorDevice }.Where(value => !string.IsNullOrWhiteSpace(value));
            var label = string.Join(" · ", origin);
            syncDetails.Children.Add(EditorTheme.Label(label.Length == 0 ? EditorStrings.Get("Source unknown") :
                EditorStrings.Format("Source: {0}", label)));
        }
        if (!syncActivity.IsVisible && syncActivity.Flyout is Flyout flyout) flyout.Hide();
    }
}
