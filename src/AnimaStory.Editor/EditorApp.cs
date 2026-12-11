using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AnimaStory;

public class EditorApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var theme = new FluentTheme();
        theme.Palettes.Add(ThemeVariant.Dark, new ColorPaletteResources { Accent = Color.Parse("#5BD894") });
        Styles.Add(theme);
        Styles.Add(new Style(selector => selector.OfType<FlyoutPresenter>().Class("editor-popup"))
        {
            Setters =
            {
                new Setter(FlyoutPresenter.BackgroundProperty, EditorTheme.Panel),
                new Setter(FlyoutPresenter.BorderBrushProperty, EditorTheme.Frame),
                new Setter(FlyoutPresenter.CornerRadiusProperty, new CornerRadius(12))
            }
        });
        Styles.Add(new StyleInclude(new Uri("avares://AnimaStory.Editor/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml")
        });
    }
}
