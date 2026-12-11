using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

public static class EditorTheme
{
    public static readonly IBrush Canvas = Brush.Parse("#161616");
    public static readonly IBrush Panel = Brush.Parse("#262626");
    public static readonly IBrush Lane = Brush.Parse("#202020");
    public static readonly IBrush Surface = Brush.Parse("#393939");
    public static readonly IBrush Frame = Brush.Parse("#525252");
    public static readonly IBrush Text = Brush.Parse("#F4F4F4");
    public static readonly IBrush Muted = Brush.Parse("#C6C6C6");
    public static readonly Color AccentColor = Color.Parse("#6FDC8C");
    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    public static readonly IBrush AccentSurface = Brush.Parse("#21392B");
    public static readonly IBrush OnAccent = Brush.Parse("#0E2115");

    public static Border Card(Control content, Thickness padding = default, int radius = 12) => new()
    {
        Background = Panel,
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
        Foreground = Text,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string text, bool primary = false) => new()
    {
        Content = text,
        Background = primary ? Accent : Surface,
        Foreground = primary ? OnAccent : Text,
        FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
        MinHeight = 42,
        MinWidth = 40,
        Padding = new Thickness(11, 6),
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(8),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    public static Button Circle(string name, Control content)
    {
        var result = Button(name);
        result.Content = content;
        result.Height = result.Width = 44;
        result.MinWidth = result.MinHeight = 44;
        result.Padding = new Thickness(0);
        result.CornerRadius = new CornerRadius(22);
        result.BorderBrush = Frame;
        result.BorderThickness = new Thickness(1);
        Avalonia.Automation.AutomationProperties.SetName(result, name);
        ToolTip.SetTip(result, name);
        return result;
    }

    public static TabControl DialogTabs(params (string Label, Control Body)[] tabs) => new()
    {
        Padding = new Thickness(0),
        ItemsSource = tabs.Select(tab => new TabItem
        {
            Header = tab.Label,
            FontSize = 14,
            Padding = new Thickness(12, 8),
            Content = tab.Body
        }).ToArray(),
        SelectedIndex = 0
    };

    public static ScrollViewer DialogScroll(Control content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
}
