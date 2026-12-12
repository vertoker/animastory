using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

public static class EditorTheme
{
    public static readonly IBrush Canvas = Brush.Parse("#1A1A1A");
    public static readonly IBrush Panel = Brush.Parse("#1E1E1E");
    public static readonly IBrush Surface = Brush.Parse("#252526");
    public static readonly IBrush Frame = Brush.Parse("#3D3F42");
    public static readonly IBrush Text = Brush.Parse("#DCE4E5");
    public static readonly IBrush Muted = Brush.Parse("#9AA0AE");
    public static readonly IBrush Hover = Brush.Parse("#464646");
    public static readonly IBrush Selection = Brush.Parse("#3A3A3A");
    public static readonly IBrush Pressed = Brush.Parse("#006AA4");
    public static readonly IBrush Danger = Brush.Parse("#502D30");
    public static readonly IBrush DangerText = Brush.Parse("#FFB9B5");
    public static readonly IBrush Lane = Panel;
    public static readonly Color AccentColor = Color.Parse("#8AB5E2");
    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    public static readonly IBrush AccentSurface = Brush.Parse("#375A6A");
    public static readonly IBrush OnAccent = Canvas;

    public static Border Card(Control content, Thickness padding = default, int radius = 8) => new()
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
            Background = primary ? AccentSurface : quiet ? Brushes.Transparent : Surface,
            Foreground = quiet ? Muted : Text,
            FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
            MinHeight = 42,
            MinWidth = 40,
            Padding = new Thickness(11, 6),
            BorderBrush = quiet ? Brushes.Transparent : Frame,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Classes.Set("primary", primary);
        button.Classes.Set("quiet", quiet);
        ToolTip.SetTip(button, text);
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
        ItemsSource = tabs.Select(tab =>
        {
            var item = new TabItem { FontSize = 14, Padding = new Thickness(12, 8), Content = tab.Body };
            EditorStrings.Bind(item, HeaderedContentControl.HeaderProperty, tab.Label);
            return item;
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
