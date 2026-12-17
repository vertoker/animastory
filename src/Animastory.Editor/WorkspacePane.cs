using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

internal sealed class WorkspacePane : Grid
{
    private readonly ContentControl body = new();
    private readonly TextBlock heading = EditorTheme.Title("", 18);
    private readonly ContentControl headerTitle = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button close = WorkspaceToolbar.DockButton("Close panel", EditorIcons.Create(EditorIcon.Close));
    private readonly Border panel;
    private readonly Border? scrim;
    private readonly TranslateTransform offset = new();
    private readonly DispatcherTimer leave = new() { Interval = TimeSpan.FromMilliseconds(145) };
    private readonly bool compact;
    private readonly bool inline;
    private IDisposable? headingTranslation;
    private const int DesktopWidth = 296;

    public WorkspacePane(bool compact, bool inline = false)
    {
        this.compact = compact;
        this.inline = inline;
        ClipToBounds = true;
        if (compact && !inline)
        {
            scrim = new Border { Background = Brush.Parse("#A0000000"), Opacity = 0 };
            scrim.PointerReleased += (_, args) => { args.Handled = true; Closed?.Invoke(); };
            SetFade(scrim);
            Children.Add(scrim);
        }

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = inline ? 4 : 12 };
        close.Click += (_, _) => Closed?.Invoke();
        Grid.SetColumn(close, 1);
        header.Children.Add(headerTitle);
        header.Children.Add(close);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,1,*"), RowSpacing = inline ? 4 : 8 };
        var rule = new Border { Background = EditorTheme.Frame };
        Grid.SetRow(rule, 1);
        Grid.SetRow(body, 2);
        content.Children.Add(new Border { Child = header, Padding = inline ? new Thickness(10, 0, 4, 0) : new Thickness(14, 4, 8, 2) });
        content.Children.Add(rule);
        body.Margin = inline ? new Thickness(10, 0, 10, 6) : new Thickness(14, 2, 14, 12);
        content.Children.Add(body);
        panel = EditorTheme.Card(content, radius: compact ? 15 : 0);
        panel.BorderBrush = EditorTheme.Frame;
        panel.BorderThickness = compact ? new Thickness(1, 1, 1, 0) : new Thickness(1, 0, 0, 0);
        if (!compact)
        {
            Width = 0;
            panel.Width = DesktopWidth;
            panel.HorizontalAlignment = HorizontalAlignment.Left;
            Transitions = new Transitions { Move(WidthProperty) };
        }
        else
        {
            if (!inline) panel.MaxHeight = 485;
            offset.Y = 14;
            offset.Transitions = new Transitions { Move(TranslateTransform.YProperty) };
            panel.RenderTransform = offset;
        }
        panel.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        panel.Opacity = 0;
        SetFade(panel);
        Children.Add(panel);
        IsVisible = false;
        leave.Tick += (_, _) => FinishDismiss();
    }

    public event Action? Closed;
    public bool IsOpen => IsVisible && IsHitTestVisible;

    public void Show(string title, Control content, Control? customTitle = null)
    {
        leave.Stop();
        headingTranslation?.Dispose();
        headingTranslation = customTitle is null ? EditorStrings.Bind(heading, TextBlock.TextProperty, title) : null;
        headerTitle.Content = customTitle ?? heading;
        body.Content = content;
        IsVisible = true;
        IsHitTestVisible = true;
        if (compact) offset.Y = 0;
        else Width = DesktopWidth;
        panel.Opacity = 1;
        if (scrim is not null) scrim.Opacity = 1;
        close.Focus();
    }

    public void Dismiss(bool immediate = false)
    {
        if (!IsVisible) return;
        leave.Stop();
        IsHitTestVisible = false;
        if (compact) offset.Y = 14;
        else Width = 0;
        panel.Opacity = 0;
        if (scrim is not null) scrim.Opacity = 0;
        if (immediate || !EditorMotion.Enabled || inline) FinishDismiss();
        else leave.Start();
    }

    private void FinishDismiss()
    {
        leave.Stop();
        IsVisible = false;
        body.Content = null;
        headerTitle.Content = null;
        headingTranslation?.Dispose();
        headingTranslation = null;
    }

    private static DoubleTransition Move(AvaloniaProperty property) =>
        new() { Property = property, Duration = EditorMotion.Duration(140), Easing = new QuadraticEaseOut() };

    private static void SetFade(Visual view) =>
        view.Transitions = new Transitions { Move(OpacityProperty) };
}
