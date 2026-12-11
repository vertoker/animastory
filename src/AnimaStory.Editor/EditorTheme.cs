using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal static class EditorTheme
{
    public static readonly IBrush Canvas = Brush.Parse("#101513");
    public static readonly IBrush Panel = Brush.Parse("#18211D");
    public static readonly IBrush Surface = Brush.Parse("#202C26");
    public static readonly IBrush Frame = Brush.Parse("#304139");
    public static readonly IBrush Muted = Brush.Parse("#A4B8AC");
    public static readonly IBrush Accent = Brush.Parse("#86E7AE");
    public static readonly IBrush OnAccent = Brush.Parse("#0F2B1D");

    public static Border Card(Control content, Thickness padding = default, int radius = 12) => new()
    {
        Background = Panel,
        BorderBrush = Frame,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = padding,
        ClipToBounds = true,
        Child = content
    };

    public static TextBlock Label(string text, double size = 12) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Muted,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static TextBlock Title(string text, double size = 15) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string text, bool primary = false) => new()
    {
        Content = text,
        Background = primary ? Accent : Surface,
        Foreground = primary ? OnAccent : Brushes.White,
        FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
        MinHeight = 42,
        MinWidth = 40,
        Padding = new Thickness(11, 6),
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(8),
        HorizontalContentAlignment = HorizontalAlignment.Center
    };
}
