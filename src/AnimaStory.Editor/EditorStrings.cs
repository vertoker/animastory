using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace AnimaStory;

public static class EditorStrings
{
    private static readonly string PreferenceFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "language.json");
    private static readonly Dictionary<string, Translation> Bindings = new(StringComparer.Ordinal);
    private static readonly Lazy<Dictionary<string, string>> English = new(() => Load("en"));
    private static Dictionary<string, string> current = new(StringComparer.Ordinal);

    private static readonly (string Code, string Name)[] SteamLocales =
    [
        ("en", "English"), ("zh-CN", "简体中文"), ("ru", "Русский"), ("es", "Español (España)"),
        ("pt-BR", "Português (Brasil)"), ("de", "Deutsch"), ("fr", "Français"), ("ja", "日本語"),
        ("pl", "Polski"), ("ko", "한국어"), ("tr", "Türkçe"), ("zh-TW", "繁體中文"),
        ("es-419", "Español (Latinoamérica)"), ("th", "ไทย"), ("uk", "Українська"), ("it", "Italiano"),
        ("cs", "Čeština"), ("hu", "Magyar")
    ];
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = SteamLocales
        .Where(locale => typeof(EditorStrings).Assembly.GetManifestResourceInfo(Resource(locale.Code)) is not null).ToArray();
    public static string Language { get; private set; } = LoadPreference();
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Language);
    public static event Action? Changed;

    static EditorStrings()
    {
        current = Language == "en" ? English.Value : Load(Language);
    }

    public static string Get(string english) => current.GetValueOrDefault(english)
        ?? English.Value.GetValueOrDefault(english) ?? english;

    public static string Format(string english, params object?[] values) =>
        string.Format(Culture, Get(english), values);

    public static void SetLanguage(string language)
    {
        if (Language == language || !Languages.Any(locale => locale.Code == language)) return;
        var catalog = language == "en" ? English.Value : Load(language);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferenceFile)!);
            var temporary = PreferenceFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(language));
                File.Move(temporary, PreferenceFile, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        current = catalog;
        Language = language;
        foreach (var binding in Bindings.Values.ToArray()) binding.NotifyChanged();
        Changed?.Invoke();
    }

    public static IDisposable Bind(AvaloniaObject target, AvaloniaProperty property, string english)
    {
        if (!Bindings.TryGetValue(english, out var translation))
        {
            translation = new Translation(english);
            Bindings.Add(english, translation);
        }
        return target.Bind(property, new Binding(nameof(Translation.Value)) { Source = translation, Mode = BindingMode.OneWay });
    }

    public static Button Button(string english, bool primary = false, bool quiet = false)
    {
        var button = EditorTheme.Button(english, primary, quiet);
        Bind(button, ContentControl.ContentProperty, english);
        Bind(button, ToolTip.TipProperty, english);
        return button;
    }

    public static Button IconButton(string english, bool primary = false, bool quiet = false)
    {
        var button = EditorTheme.Button(english, primary, quiet);
        Bind(button, ToolTip.TipProperty, english);
        return button;
    }

    public static TextBlock Label(string english, double size = 12)
    {
        var label = EditorTheme.Label(english, size);
        Bind(label, TextBlock.TextProperty, english);
        return label;
    }

    public static TextBlock Title(string english, double size = 15)
    {
        var title = EditorTheme.Title(english, size);
        Bind(title, TextBlock.TextProperty, english);
        return title;
    }

    public static MenuItem Menu(string english)
    {
        var item = new MenuItem();
        Bind(item, HeaderedSelectingItemsControl.HeaderProperty, english);
        return item;
    }

    private static string LoadPreference()
    {
        try
        {
            if (File.Exists(PreferenceFile) && JsonSerializer.Deserialize<string>(File.ReadAllText(PreferenceFile)) is { } saved
                && Languages.Any(locale => locale.Code == saved))
                return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return "en";
    }

    private static Dictionary<string, string> Load(string language)
    {
        using var stream = typeof(EditorStrings).Assembly.GetManifestResourceStream(Resource(language))
            ?? throw new InvalidOperationException($"Missing UI strings for '{language}'.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"Empty UI strings for '{language}'.");
    }

    private static string Resource(string code) => $"Animastory.Strings.{code}.json";

    private sealed class Translation(string key) : INotifyPropertyChanged
    {
        public string Value => Get(key);
        public event PropertyChangedEventHandler? PropertyChanged;
        public void NotifyChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }
}
