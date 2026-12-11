using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

public static class EditorTheme
{
    public static readonly IBrush Canvas = Brush.Parse("#151719");
    public static readonly IBrush Panel = Brush.Parse("#21252A");
    public static readonly IBrush Lane = Brush.Parse("#1B1E22");
    public static readonly IBrush Surface = Brush.Parse("#2D343B");
    public static readonly IBrush Frame = Brush.Parse("#3C444D");
    public static readonly IBrush Text = Brush.Parse("#F0F2F4");
    public static readonly IBrush Muted = Brush.Parse("#B8C0C9");
    public static readonly Color AccentColor = Color.Parse("#78DEA0");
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

    public static Button Button(string text, bool primary = false, bool quiet = false)
    {
        var button = new Button
        {
            Content = text,
            Classes = { "editor-action" },
            Background = primary ? Accent : quiet ? Brushes.Transparent : Surface,
            Foreground = primary ? OnAccent : quiet ? Muted : Text,
            FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
            MinHeight = 42,
            MinWidth = 40,
            Padding = new Thickness(11, 6),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Classes.Set("primary", primary);
        button.Classes.Set("quiet", quiet);
        return button;
    }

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
