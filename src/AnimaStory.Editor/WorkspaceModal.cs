using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal sealed class WorkspaceModal : Grid
{
    private readonly ContentControl body = new();
    private readonly TextBlock heading = EditorTheme.Title("", 22);
    private readonly Button close = EditorTheme.Circle("Close dialog", new TextBlock { Text = "×", FontSize = 23 });
    private readonly Border panel;

    public WorkspaceModal(bool compact)
    {
        var scrim = new Border { Background = Brush.Parse("#B0080A0B") };
        scrim.PointerPressed += (_, args) => { args.Handled = true; Closed?.Invoke(); };
        Children.Add(scrim);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        AutomationProperties.SetName(close, "Close dialog");
        close.Click += (_, _) => Closed?.Invoke();
        Grid.SetColumn(close, 1);
        header.Children.Add(heading);
        header.Children.Add(close);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 9 };
        Grid.SetRow(body, 1);
        content.Children.Add(header);
        content.Children.Add(body);
        panel = EditorTheme.Card(content, new Thickness(compact ? 19 : 23), radius: 23);
        panel.BorderBrush = EditorTheme.Frame;
        panel.BorderThickness = new Thickness(1);
        panel.MaxWidth = compact ? 440 : 530;
        panel.Margin = new Thickness(compact ? 10 : 35);
        panel.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        Children.Add(panel);
        SizeChanged += (_, args) => panel.MaxHeight = Math.Max(0, args.NewSize.Height - panel.Margin.Top - panel.Margin.Bottom);
        IsVisible = false;
    }

    public event Action? Closed;

    public void Show(string title, Control content)
    {
        heading.Text = title;
        body.Content = content;
        IsVisible = true;
        close.Focus(NavigationMethod.Pointer);
    }

    public void Dismiss()
    {
        IsVisible = false;
        body.Content = null;
    }
}
