using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly TextBlock actionText = EditorTheme.Label("", 13);
    private readonly Border actionNotice = new()
    {
        IsVisible = false, IsHitTestVisible = false, MaxWidth = 440,
        Margin = new Thickness(12, 8, 12, 68), Padding = new Thickness(12, 7),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        CornerRadius = new CornerRadius(6), Background = EditorTheme.Surface,
        BorderThickness = new Thickness(1), BorderBrush = EditorTheme.Frame
    };
    private readonly DispatcherTimer noticeTimer = new();

    private Control BuildActionNotice()
    {
        actionText.TextWrapping = TextWrapping.Wrap;
        actionText.Foreground = Brushes.White;
        actionNotice.Child = actionText;
        noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); actionNotice.IsVisible = false; };
        return actionNotice;
    }

    private void NotifyAction(string text, bool error = false, bool busy = false)
    {
        if (lifetime.IsCancellationRequested) return;
        noticeTimer.Stop();
        actionText.Text = text;
        actionNotice.IsVisible = true;
        if (busy) return;
        noticeTimer.Interval = TimeSpan.FromSeconds(error ? 6 : 2);
        noticeTimer.Start();
    }
}
