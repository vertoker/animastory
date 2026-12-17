using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.TextInput;

namespace Animastory;

internal sealed class EditorNumberBox : NumericUpDown
{
    public EditorNumberBox() => TextConverter = new NumericText(this);

    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    public event Action? Submitted;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (e.NameScope.Find<TextBox>("PART_TextBox") is not { } input) return;
        TextInputOptions.SetContentType(input, TextInputContentType.Number);
        TextInputOptions.SetReturnKeyType(input, TextInputReturnKeyType.Done);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Enter) return;
        var submit = !e.Handled && Value.HasValue;
        e.Handled = true;
        if (submit) Submitted?.Invoke();
    }

    private sealed class NumericText(EditorNumberBox field) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not string text) return null;
            var style = field.FormatString == "0" ? NumberStyles.Integer : NumberStyles.Integer | NumberStyles.AllowDecimalPoint;
            // The operating system, physical keyboard and selected IME can use different decimal separators.
            return decimal.Parse(text.Replace(',', '.').Replace('−', '-'), style, CultureInfo.InvariantCulture);
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            (value as decimal?)?.ToString(field.FormatString, field.NumberFormat ?? culture.NumberFormat);
    }
}
