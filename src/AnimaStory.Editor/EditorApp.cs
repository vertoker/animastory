using Avalonia;
using Avalonia.Styling;
using Avalonia.Media;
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
    }
}
