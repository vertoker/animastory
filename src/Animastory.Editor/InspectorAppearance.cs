using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Animastory;

internal sealed class InspectorAppearance : StackPanel
{
    private readonly Slider scale = MakeSlider("Scale", 10, 400, 100);
    private readonly NumericUpDown x = Number("Position X", -100, 100, 0);
    private readonly NumericUpDown y = Number("Position Y", -100, 100, 0);
    private readonly Slider opacity = MakeSlider("Opacity", 0, 100, 100);
    private bool syncing;
    private readonly List<Action> cancelGestures = [];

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
    public event Action? GestureStarted;
    public event Action<bool>? GestureCompleted;

    public void CancelGesture()
    {
        foreach (var cancel in cancelGestures) cancel();
    }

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
        TrackSliderGesture(slider);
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
        caption.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        var scrub = NumericScrub.Label(caption, number, 1m, started: () => GestureStarted?.Invoke(),
            completed: committed => GestureCompleted?.Invoke(committed), registerCancel: cancelGestures.Add);
        var unit = EditorTheme.Label("%", 11);
        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { number, unit } };
        var field = new Grid { ColumnDefinitions = new ColumnDefinitions("76,*,80"),
            RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8,
            Children = { scrub, slider, values } };
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(values, 2);
        void LayoutCaption()
        {
            var measured = new Avalonia.Media.FormattedText(caption.Text ?? "", System.Globalization.CultureInfo.CurrentUICulture,
                Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(caption.FontFamily, caption.FontStyle, caption.FontWeight),
                caption.FontSize, Avalonia.Media.Brushes.White);
            var stacked = measured.Width > 56;
            Grid.SetColumnSpan(scrub, stacked ? 3 : 1);
            Grid.SetRow(slider, stacked ? 1 : 0);
            Grid.SetColumn(slider, stacked ? 0 : 1);
            Grid.SetColumnSpan(slider, stacked ? 2 : 1);
            Grid.SetRow(values, stacked ? 1 : 0);
        }
        caption.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBlock.TextProperty) LayoutCaption();
        };
        LayoutCaption();
        return field;
    }

    private void TrackSliderGesture(Slider slider)
    {
        IPointer? pointer = null;
        TopLevel? top = null;
        InputElement? capturedInput = null;
        double initial = 0;
        void CaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (pointer == e.Pointer) Finish(false);
        }
        void WatchCapture()
        {
            if (pointer?.Captured is not InputElement captured || captured == capturedInput) return;
            capturedInput?.RemoveHandler(InputElement.PointerCaptureLostEvent, CaptureLost);
            capturedInput = captured;
            capturedInput.AddHandler(InputElement.PointerCaptureLostEvent, CaptureLost, RoutingStrategies.Direct);
        }
        void Detach()
        {
            capturedInput?.RemoveHandler(InputElement.PointerCaptureLostEvent, CaptureLost);
            capturedInput = null;
            if (top is null) return;
            top.RemoveHandler(InputElement.KeyDownEvent, KeyDown);
            top.RemoveHandler(InputElement.PointerReleasedEvent, Released);
            top = null;
        }
        void Finish(bool commit)
        {
            if (pointer is null) return;
            var old = pointer;
            pointer = null;
            Detach();
            if (!commit) slider.Value = initial;
            GestureCompleted?.Invoke(commit);
            if (!commit && old.Captured is Visual captured &&
                (captured == slider || captured.GetVisualAncestors().Contains(slider))) old.Capture(null);
        }
        void KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || pointer is null) return;
            Finish(false);
            e.Handled = true;
        }
        void Released(object? sender, PointerReleasedEventArgs e)
        {
            if (pointer == e.Pointer) Finish(true);
        }
        cancelGestures.Add(() => Finish(false));
        slider.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (pointer is not null || !e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed) return;
            pointer = e.Pointer;
            initial = slider.Value;
            top = TopLevel.GetTopLevel(slider);
            top?.AddHandler(InputElement.KeyDownEvent, KeyDown, RoutingStrategies.Tunnel);
            top?.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
            GestureStarted?.Invoke();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(InputElement.PointerPressedEvent, (_, _) => WatchCapture(), RoutingStrategies.Bubble, handledEventsToo: true);
        slider.AddHandler(InputElement.PointerMovedEvent, (_, _) => WatchCapture(), RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(InputElement.PointerCaptureLostEvent, (_, e) =>
        {
            if (pointer == e.Pointer) Finish(false);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private Grid Axis(string label, NumericUpDown number)
    {
        var axis = NumericScrub.Label(EditorTheme.Label(label, 11), number, 1m, started: () => GestureStarted?.Invoke(),
            completed: committed => GestureCompleted?.Invoke(committed), registerCancel: cancelGestures.Add);
        var unit = EditorTheme.Label("%", 11);
        number.Width = double.NaN;
        number.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(number, 1);
        Grid.SetColumn(unit, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("29,*,12"), ColumnSpacing = 4,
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
