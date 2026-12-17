using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

internal sealed class ClipSourcePickerView : Grid
{
    private readonly TaskCompletionSource<MediaAsset?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TextBox search = new() { MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center };

    public ClipSourcePickerView(IReadOnlyList<MediaAsset> candidates, bool compact)
    {
        Focusable = true;
        Background = compact ? EditorTheme.Canvas : Brush.Parse("#B00A0A0A");
        EditorStrings.Bind(search, TextBox.PlaceholderTextProperty, "Search media");
        EditorStrings.Bind(search, AutomationProperties.NameProperty, "Search media");
        search.IsVisible = candidates.Count > 0;
        var empty = EditorStrings.Label(candidates.Count == 0 ? "Import media long enough to cover this clip." : "No matching media");
        empty.TextWrapping = TextWrapping.Wrap;
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.IsHitTestVisible = false;
        var list = new ListBox { Background = Brushes.Transparent };
        list.Classes.Add("assets");
        list.Classes.Add("replacement-sources");
        list.ItemTemplate = new FuncDataTemplate<MediaAsset>((asset, _) => asset is null ? null : BuildRow(asset));
        var replace = EditorStrings.Button("Replace source", primary: true);
        var cancel = EditorStrings.Button("Cancel", quiet: true);
        var actions = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 6, Children = { cancel, replace } };
        cancel.HorizontalAlignment = replace.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.MinHeight = replace.MinHeight = 44;
        SetColumn(replace, 1);
        cancel.Click += (_, _) => Cancel();
        replace.Click += (_, _) => { if (list.SelectedItem is MediaAsset asset) result.TrySetResult(asset); };
        list.SelectionChanged += (_, _) => replace.IsEnabled = list.SelectedItem is MediaAsset;
        search.TextChanged += (_, _) => Filter();

        var content = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 8,
            Children = { EditorStrings.Title("Replace source", compact ? 20 : 16), search } };
        SetRow(search, 1);
        var files = new Grid { Children = { list, empty } };
        SetRow(files, 2);
        content.Children.Add(files);
        SetRow(actions, 3);
        content.Children.Add(actions);

        var card = EditorTheme.Card(content, new Thickness(12), compact ? 0 : 8);
        if (!compact)
        {
            card.Margin = new Thickness(24);
            card.MaxWidth = 440;
            card.MaxHeight = Math.Min(480, 148 + Math.Max(80, candidates.Count * 45d));
            card.BorderBrush = EditorTheme.Frame;
            card.BorderThickness = new Thickness(1);
        }
        Children.Add(card);
        Filter();

        void Filter()
        {
            var query = search.Text?.Trim() ?? "";
            var matches = candidates.Where(asset => asset.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.ItemsSource = matches;
            empty.IsVisible = matches.Length == 0;
            replace.IsEnabled = list.SelectedItem is MediaAsset;
        }
    }

    public Task<MediaAsset?> ChooseAsync(bool focusSearch, CancellationToken cancellation)
    {
        if (!focusSearch || !search.IsVisible || !search.Focus()) Focus();
        return result.Task.WaitAsync(cancellation);
    }

    public void Cancel() => result.TrySetResult(null);

    private static Control BuildRow(MediaAsset asset)
    {
        var name = EditorTheme.Title(asset.Name, 13);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = EditorTheme.Label(asset.IsStill ? Path.GetExtension(asset.Name).TrimStart('.').ToUpperInvariant()
            : TimelineSurface.FormatTime(asset.DurationMs, false));
        var row = new Grid { MinHeight = 44, Margin = new Thickness(8, 0), ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 8, Children = { name, details } };
        SetColumn(details, 1);
        ToolTip.SetTip(row, asset.Name);
        return row;
    }
}
