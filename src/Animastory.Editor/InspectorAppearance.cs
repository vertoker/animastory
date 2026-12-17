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
    private readonly Slider scaleX = MakeSlider("Scale X", 10, 400, 100);
    private readonly Slider scaleY = MakeSlider("Scale Y", 10, 400, 100);
    private readonly NumericUpDown x = Number("Position X", 0, 100, 50);
    private readonly NumericUpDown y = Number("Position Y", 0, 100, 50);
    private readonly NumericUpDown angle = Number("Rotation", -180, 180, 0);
    private ClipAppearance displayed = ClipAppearance.Default;
    private readonly Slider opacity = MakeSlider("Opacity", 0, 100, 100);
    private bool syncing;
    private readonly List<Action> cancelGestures = [];
    private readonly StackPanel sizes = new() { Spacing = 6 };
    private readonly StackPanel position = new() { Spacing = 6 };
    private readonly Grid rotationField;

    public Button Reset { get; } = EditorStrings.Button("Reset");

    public InspectorAppearance(bool compact = false)
    {
        Spacing = 6;
        Reset.MinHeight = compact ? 44 : 26;
        Reset.Padding = new Thickness(8, 1);
        Reset.FontSize = compact ? 12 : 11;
        Reset.Click += (_, _) =>
        {
            Set(ClipAppearance.Default);
            Changed?.Invoke(ClipAppearance.Default);
        };
        if (!compact)
        {
            var title = EditorStrings.Title("Transform", 13);
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { title, Reset } };
            Grid.SetColumn(Reset, 1);
            Children.Add(header);
        }
        sizes.Children.Add(Field("Scale X", scaleX));
        sizes.Children.Add(Field("Scale Y", scaleY));
        position.Children.Add(EditorStrings.Label("Position", 11));
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 7 };
        var horizontal = Axis("X", x);
        var vertical = Axis("Y", y);
        Grid.SetColumn(vertical, 1);
        fields.Children.Add(horizontal);
        fields.Children.Add(vertical);
        position.Children.Add(fields);
        var rotation = NumericScrub.Label(EditorStrings.Label("Rotation", 12), angle, 1,
            started: () => GestureStarted?.Invoke(), completed: ok => GestureCompleted?.Invoke(ok), registerCancel: cancelGestures.Add);
        var degrees = EditorTheme.Label("°", 12);
        Grid.SetColumn(angle, 1);
        Grid.SetColumn(degrees, 2);
        rotationField = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 5, Children = { rotation, angle, degrees } };
        Children.Add(new Grid { RowDefinitions = new("Auto,Auto,Auto"), RowSpacing = 6, Children = { sizes, position, rotationField } });
        Prioritize(TimelineEditor.GizmoMode.Scale);
        angle.ValueChanged += (_, _) => Report();
        x.FormatString = y.FormatString = angle.FormatString = "0.##";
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

    // Keep the active tool's values above the fold without recreating focused inputs.
    public void Prioritize(TimelineEditor.GizmoMode mode)
    {
        Grid.SetRow(sizes, mode == TimelineEditor.GizmoMode.Scale ? 0 : 1);
        Grid.SetRow(position, mode == TimelineEditor.GizmoMode.Move ? 0 : mode == TimelineEditor.GizmoMode.Rotate ? 2 : 1);
        Grid.SetRow(rotationField, mode == TimelineEditor.GizmoMode.Rotate ? 0 : 2);
    }

    public void CancelGesture()
    {
        foreach (var cancel in cancelGestures) cancel();
    }

    public void Set(ClipAppearance appearance)
    {
        syncing = true;
        scaleX.Value = appearance.ScaleX * 100;
        scaleY.Value = appearance.ScaleY * 100;
        displayed = appearance;
        x.Value = Math.Clamp(50m + (decimal)appearance.X * 100, 0, 100);
        y.Value = Math.Clamp(50m - (decimal)appearance.Y * 100, 0, 100);
        angle.Value = (decimal)appearance.Rotation;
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
        var number = new EditorNumberBox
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
        if (syncing || x.Value is not decimal horizontal || y.Value is not decimal vertical || angle.Value is not decimal degrees) return;
        // Legacy projects may use off-canvas centres. Editing opacity must not move them.
        var dx = (double)((horizontal - 50) / 100);
        var dy = (double)((50 - vertical) / 100);
        displayed = new ClipAppearance(scaleX.Value / 100,
            Math.Clamp(displayed.X, -.5, .5) == dx ? displayed.X : dx,
            Math.Clamp(displayed.Y, -.5, .5) == dy ? displayed.Y : dy, opacity.Value / 100, (double)degrees,
            scaleX.Value == scaleY.Value ? null : scaleY.Value / 100);
        Changed?.Invoke(displayed);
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
