using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace AnimaStory;

internal sealed class InspectorAppearance : StackPanel
{
    private readonly Slider scale = MakeSlider("Scale", 10, 400, 100);
    private readonly NumericUpDown x = Number("Position X", -100, 100, 0);
    private readonly NumericUpDown y = Number("Position Y", -100, 100, 0);
    private readonly Slider opacity = MakeSlider("Opacity", 0, 100, 100);
    private bool syncing;

    public InspectorAppearance()
    {
        Spacing = 6;
        var title = EditorStrings.Title("Transform", 13);
        var reset = EditorStrings.Button("Reset");
        reset.MinHeight = 26;
        reset.Padding = new Thickness(8, 1);
        reset.FontSize = 11;
        reset.Click += (_, _) =>
        {
            Set(ClipAppearance.Default);
            Changed?.Invoke(ClipAppearance.Default);
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { title, reset } };
        Grid.SetColumn(reset, 1);
        Children.Add(header);
        Children.Add(Field("Scale", scale));
        Children.Add(EditorStrings.Label("Position", 11));
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 7 };
        var horizontal = Axis("X", x);
        var vertical = Axis("Y", y);
        Grid.SetColumn(vertical, 1);
        fields.Children.Add(horizontal);
        fields.Children.Add(vertical);
        Children.Add(fields);
        var rule = new Separator { Margin = new Thickness(0, 6, 0, 3) };
        Children.Add(rule);
        Children.Add(EditorStrings.Title("Compositing", 13));
        Children.Add(Field("Opacity", opacity));
        x.ValueChanged += (_, _) => Report();
        y.ValueChanged += (_, _) => Report();
    }

    public event Action<ClipAppearance>? Changed;

    public void Set(ClipAppearance appearance)
    {
        syncing = true;
        scale.Value = appearance.Scale * 100;
        x.Value = (decimal)(appearance.X * 100);
        y.Value = (decimal)(appearance.Y * 100);
        opacity.Value = appearance.Opacity * 100;
        syncing = false;
    }

    private Grid Field(string label, Slider slider)
    {
        var number = Number(label + " percent", (decimal)slider.Minimum, (decimal)slider.Maximum, (decimal)slider.Value);
        slider.PropertyChanged += (_, change) =>
        {
            if (change.Property != RangeBase.ValueProperty) return;
            number.Value = (decimal)slider.Value;
            Report();
        };
        number.ValueChanged += (_, args) =>
        {
            if (args.NewValue is decimal value) slider.Value = (double)value;
        };
        var caption = EditorStrings.Label(label, 12);
        caption.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        NumericScrub.Attach(caption, number, 1m);
        var unit = EditorTheme.Label("%", 11);
        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { number, unit } };
        var field = new Grid { ColumnDefinitions = new ColumnDefinitions("76,*,80"), ColumnSpacing = 8,
            Children = { caption, slider, values } };
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(values, 2);
        return field;
    }

    private static Grid Axis(string label, NumericUpDown number)
    {
        var axis = EditorTheme.Label(label, 11);
        NumericScrub.Attach(axis, number, 1m);
        var unit = EditorTheme.Label("%", 11);
        number.Width = double.NaN;
        number.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(number, 1);
        Grid.SetColumn(unit, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("10,*,12"), ColumnSpacing = 4,
            Children = { axis, number, unit }
        };
    }

    private static NumericUpDown Number(string name, decimal minimum, decimal maximum, decimal value)
    {
        var number = new NumericUpDown
        {
            MinWidth = 0, Width = 62, Height = 32, MinHeight = 32, Padding = new Thickness(4, 1),
            Minimum = minimum, Maximum = maximum, Value = value, FormatString = "0",
            ShowButtonSpinner = false, FontSize = 12, HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(number, name);
        return number;
    }

    private void Report()
    {
        if (!syncing && x.Value is decimal horizontal && y.Value is decimal vertical)
            Changed?.Invoke(new ClipAppearance(scale.Value / 100, (double)horizontal / 100, (double)vertical / 100, opacity.Value / 100));
    }

    private static Slider MakeSlider(string label, double min, double max, double value)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true,
            SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(slider, label);
        return slider;
    }
}
