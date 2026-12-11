using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal static class DesktopFrame
{
    private static readonly Geometry MaximizeIcon = Geometry.Parse("M 2,2 H 14 V 14 H 2 Z M 3,3 V 13 H 13 V 3 Z");
    private static readonly Geometry RestoreIcon = Geometry.Parse("M 5,1 H 15 V 11 H 13 V 3 H 5 Z M 1,5 H 11 V 15 H 1 Z M 2,6 V 14 H 10 V 6 Z");

    public static Control Build(Window window, Control editor)
    {
        window.ExtendClientAreaToDecorationsHint = true;
        window.WindowDecorations = WindowDecorations.BorderOnly;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            window.Opened += (_, _) =>
            {
                if (window.TryGetPlatformHandle() is not { } native) return;
                int round = 2;
                _ = DwmSetWindowAttribute(native.Handle, 33, ref round, sizeof(int));
            };
        }

        var title = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(15, 0, 0, 0),
            Child = new TextBlock { Text = "AnimaStory", FontWeight = FontWeight.SemiBold, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Brush.Parse("#DCEAE2") }
        };
        WindowDecorationProperties.SetElementRole(title, WindowDecorationsElementRole.TitleBar);
        var minimize = Caption("Minimize", Geometry.Parse("M 2,8 H 14 V 9 H 2 Z"));
        var maximize = Caption("Maximize", MaximizeIcon);
        var close = Caption("Close", Geometry.Parse("M 3,2 L 8,7 L 13,2 L 14,3 L 9,8 L 14,13 L 13,14 L 8,9 L 3,14 L 2,13 L 7,8 L 2,3 Z"));
        minimize.Click += (_, _) => window.WindowState = WindowState.Minimized;
        maximize.Click += (_, _) => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        close.Click += (_, _) => window.Close();
        window.PropertyChanged += (_, change) =>
        {
            if (change.Property != Window.WindowStateProperty) return;
            var stretched = window.WindowState == WindowState.Maximized;
            ((PathIcon)maximize.Content!).Data = stretched ? RestoreIcon : MaximizeIcon;
            var label = stretched ? "Restore window" : "Maximize";
            Avalonia.Automation.AutomationProperties.SetName(maximize, label);
            ToolTip.SetTip(maximize, label);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { minimize, maximize, close } };
        Grid.SetColumn(buttons, 1);
        var header = new Grid { Background = Brush.Parse("#111814"), ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { title, buttons }, MinHeight = 37 };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush.Parse("#111814") };
        Grid.SetRow(editor, 1);
        root.Children.Add(header);
        root.Children.Add(editor);
        return root;
    }

    private static Button Caption(string title, Geometry glyph)
    {
        var button = new Button { Width = 44, Height = 37, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new PathIcon { Width = 13, Height = 13, Data = glyph } };
        Avalonia.Automation.AutomationProperties.SetName(button, title);
        ToolTip.SetTip(button, title);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        return button;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}
