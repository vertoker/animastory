using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Animastory;

public class EditorApp : Application
{
    public const string ProductName = "Animastory";

    protected virtual bool MotionEnabled => true;

    public static AppBuilder UseEditorFonts(AppBuilder builder) =>
        builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var theme = new FluentTheme();
        theme.Palettes.Add(ThemeVariant.Dark, new ColorPaletteResources { Accent = EditorTheme.AccentColor });
        Styles.Add(theme);
        EditorMotion.Enabled = MotionEnabled;
        ScrollProximity.Install();
        Resources["EditorActionDuration"] = EditorMotion.Duration(80);
        Resources["EditorCanvas"] = EditorTheme.Canvas;
        Resources["EditorControl"] = EditorTheme.Surface;
        Resources["EditorFrame"] = EditorTheme.Frame;
        Resources["EditorText"] = EditorTheme.Text;
        Resources["EditorMuted"] = EditorTheme.Muted;
        Resources["EditorHover"] = EditorTheme.Hover;
        Resources["EditorSelection"] = EditorTheme.Selection;
        Resources["EditorPressed"] = EditorTheme.Pressed;
        Resources["EditorAccent"] = EditorTheme.Accent;
        Resources["EditorAccentSurface"] = EditorTheme.AccentSurface;
        Resources["CaptionButtonBackground"] = EditorTheme.Selection;
        Resources["CaptionButtonBorderBrush"] = EditorTheme.Frame;
        Resources["CaptionButtonCloseBackground"] = EditorTheme.Danger;
        Resources["CaptionButtonCloseBorderBrush"] = EditorTheme.Danger;
        UpdateCaptionStrings();
        EditorStrings.Changed += UpdateCaptionStrings;
        Styles.Add(new StyleInclude(new Uri("avares://Animastory.Editor/"))
        {
            Source = new Uri("avares://Animastory.Editor/EditorInteractions.axaml")
        });
        Styles.Add(new Style(selector => selector.OfType<TextBox>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)) }
        });
        Styles.Add(new Style(selector => selector.OfType<ComboBox>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)) }
        });
        Styles.Add(new StyleInclude(new Uri("avares://Animastory.Editor/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml")
        });
    }

    private void UpdateCaptionStrings()
    {
        Resources["EditorCaptionFullScreen"] = EditorStrings.Get("Toggle full screen (F11)");
        Resources["EditorCaptionMinimize"] = EditorStrings.Get("Minimize");
        Resources["EditorCaptionMaximize"] = EditorStrings.Get("Maximize or restore");
        Resources["EditorCaptionClose"] = EditorStrings.Get("Close");
    }
}
