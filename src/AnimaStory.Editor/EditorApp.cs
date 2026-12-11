using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AnimaStory;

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
        Resources["EditorActionDuration"] = EditorMotion.Duration(80);
        Resources["CaptionButtonBackground"] = Brush.Parse("#383838");
        Resources["CaptionButtonBorderBrush"] = Brush.Parse("#555555");
        Resources["CaptionButtonCloseBackground"] = Brush.Parse("#7D4246");
        Resources["CaptionButtonCloseBorderBrush"] = Brush.Parse("#6D373B");
        Styles.Add(new StyleInclude(new Uri("avares://AnimaStory.Editor/"))
        {
            Source = new Uri("avares://AnimaStory.Editor/EditorInteractions.axaml")
        });
        Styles.Add(new Style(selector => selector.OfType<TextBox>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)) }
        });
        Styles.Add(new Style(selector => selector.OfType<ComboBox>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)) }
        });
        Styles.Add(new StyleInclude(new Uri("avares://AnimaStory.Editor/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml")
        });
    }
}
