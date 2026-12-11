using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimaStory;

internal sealed class WorkspacePane : Grid
{
    private readonly ContentControl body = new();
    private readonly TextBlock heading = EditorTheme.Title("", 18);
    private readonly Button close = WorkspaceToolbar.DockButton("Close panel", EditorIcons.Create(EditorIcon.Close));

    public WorkspacePane(bool compact, bool inline = false)
    {
        if (compact && !inline)
        {
            var scrim = new Border { Background = Brush.Parse("#80000000") };
            scrim.PointerPressed += (_, args) => { args.Handled = true; Closed?.Invoke(); };
            Children.Add(scrim);
        }

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        close.Click += (_, _) => Closed?.Invoke();
        Grid.SetColumn(close, 1);
        header.Children.Add(heading);
        header.Children.Add(close);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 9 };
        Grid.SetRow(body, 1);
        content.Children.Add(header);
        content.Children.Add(body);
        var panel = EditorTheme.Card(content, new Thickness(compact ? 14 : 16, 8, compact ? 14 : 16, 12), radius: compact ? 14 : 0);
        panel.BorderBrush = EditorTheme.Frame;
        panel.BorderThickness = compact ? new Thickness(1, 1, 1, 0) : new Thickness(1, 0, 0, 0);
        if (!compact) Width = 287;
        else if (!inline) panel.MaxHeight = 485;
        panel.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        Children.Add(panel);
        IsVisible = false;
    }

    public event Action? Closed;

    public void Show(string title, Control content)
    {
        heading.Text = title;
        body.Content = content;
        IsVisible = true;
    }

    public void Dismiss()
    {
        IsVisible = false;
        body.Content = null;
    }
}
